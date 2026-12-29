using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace CnC3ModLoader;

/// <summary>
/// Native (no Python) injector for C&C3 1.9 MCV hotkeys: F9=GDI, F10=NOD, F11=Scrin(AlienMCV).
/// Calls the engine's own ThingFactory::newThing (0x6746D3) on the game's main thread via a
/// 6-byte inline hook at 0x7BB1DC. See HOTKEY_MCV_INTEGRATION_GUIDE.md for the reverse-engineered
/// addresses and safety rules.
/// </summary>
internal sealed class McvHotkeyInjector
{
    private const uint HookAddr = 0x7BB1DC;
    private static readonly byte[] Orig = { 0x8B, 0x47, 0x60, 0x8B, 0x48, 0x10 };
    private const uint HookRet = HookAddr + 6;

    private const uint GTf = 0x00BEE3F0;
    private const uint GPl = 0x00BE4EE8;
    private const uint GGl = 0x00BE534C;
    private const uint GView = 0x00BE1A28;

    private const uint FnFind = 0x006746B9;
    private const uint FnTeam = 0x00497969;
    private const uint FnNew = 0x006746D3;
    private const uint FnSetPos = 0x00672B7E;
    private const uint FnSetOri = 0x00672C28;
    private const uint FnCreated = 0x005DED5C;

    private static readonly uint[] Vks = { 0x78, 0x79, 0x7A };        // F9, F10, F11
    private static readonly uint[] Hashes = { 0x52935296, 0x084336F2, 0x30E33C29 }; // GDIMCV, NODMCV, AlienMCV

    private const uint PageSize = 0x4000;
    private const uint OFlag = 0x1000;
    private const uint OCount = 0x1010;
    private const uint OLast = 0x1014;
    private const uint OHits = 0x1018;
    private const uint OCoord = 0x1020;
    private const uint OAngle = 0x1030;
    private const uint OInfo = 0x1040;
    private const uint ODyn = 0x1060;

    private const uint ProcessAllAccess = 0x1FFFFF;
    private const uint MemCommit = 0x1000;
    private const uint MemReserve = 0x2000;
    private const uint MemRelease = 0x8000;
    private const uint PageExecuteRw = 0x40;
    private const uint ThreadSuspendResume = 0x0002;
    private const uint ListModules32Bit = 0x01;
    private const uint Th32CsSnapThread = 0x0004;

    private readonly Action<string> _log;
    private IntPtr _hProcess;
    private IntPtr _page;
    private int _pid;
    private bool _installed;
    private CancellationTokenSource? _cts;

    public McvHotkeyInjector(Action<string> log) => _log = log;

    public bool Installed => _installed;

    [StructLayout(LayoutKind.Sequential)]
    private struct ThreadEntry32
    {
        public uint dwSize;
        public uint cntUsage;
        public uint th32ThreadID;
        public uint th32OwnerProcessID;
        public int tpBasePri;
        public int tpDeltaPri;
        public uint dwFlags;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, int dwProcessId);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool ReadProcessMemory(IntPtr hProcess, IntPtr lpBaseAddress, byte[] lpBuffer,
        int nSize, out int lpNumberOfBytesRead);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool WriteProcessMemory(IntPtr hProcess, IntPtr lpBaseAddress, byte[] lpBuffer,
        int nSize, out int lpNumberOfBytesWritten);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr VirtualAllocEx(IntPtr hProcess, IntPtr lpAddress, uint dwSize,
        uint flAllocationType, uint flProtect);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool VirtualFreeEx(IntPtr hProcess, IntPtr lpAddress, uint dwSize, uint dwFreeType);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr CreateToolhelp32Snapshot(uint dwFlags, uint th32ProcessID);
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Ansi)]
    private static extern bool Thread32First(IntPtr hSnapshot, ref ThreadEntry32 lpte);
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Ansi)]
    private static extern bool Thread32Next(IntPtr hSnapshot, ref ThreadEntry32 lpte);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenThread(uint dwDesiredAccess, bool bInheritHandle, uint dwThreadId);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint SuspendThread(IntPtr hThread);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint ResumeThread(IntPtr hThread);
    [DllImport("psapi.dll", SetLastError = true)]
    private static extern bool EnumProcessModulesEx(IntPtr hProcess, IntPtr[] lphModule, uint cb,
        out uint lpcbNeeded, uint dwFilterFlag);
    [DllImport("psapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern uint GetModuleBaseNameW(IntPtr hProcess, IntPtr hModule,
        [Out] char[] lpBaseName, uint nSize);

    private static byte[]? Rd(IntPtr h, uint addr, int size)
    {
        var buf = new byte[size];
        if (!ReadProcessMemory(h, (IntPtr)addr, buf, size, out int n)) return null;
        if (n != size) return null;
        return buf;
    }

    private static bool Wr(IntPtr h, uint addr, byte[] data) =>
        WriteProcessMemory(h, (IntPtr)addr, data, data.Length, out int n) && n == data.Length;

    private static uint U32(byte[] b, int off) => BitConverter.ToUInt32(b, off);
    private static byte[] U32Bytes(uint v) => BitConverter.GetBytes(v);
    private static byte[] I32Bytes(int v) => BitConverter.GetBytes(v);

    private static uint FindApi(IntPtr h, string dllName, string funcName)
    {
        var mods = new IntPtr[256];
        if (!EnumProcessModulesEx(h, mods, (uint)(mods.Length * IntPtr.Size), out uint needed, ListModules32Bit))
            return 0;
        int count = (int)(needed / (uint)IntPtr.Size);
        var nameBuf = new char[260];
        for (int i = 0; i < count && i < mods.Length; i++)
        {
            uint baseAddr = (uint)mods[i].ToInt64();
            uint got = GetModuleBaseNameW(h, mods[i], nameBuf, (uint)nameBuf.Length);
            string modName = new string(nameBuf, 0, (int)got);
            if (!modName.Equals(dllName, StringComparison.OrdinalIgnoreCase)) continue;

            byte[]? pe = Rd(h, baseAddr, 0x400);
            if (pe == null) continue;
            uint peOff = U32(pe, 0x3C);
            uint expRva = U32(pe, (int)peOff + 24 + 0x60);
            byte[]? exp = Rd(h, baseAddr + expRva, 0x1000);
            if (exp == null) continue;
            uint nFuncs = U32(exp, 0x14);
            uint namesRva = U32(exp, 0x20);
            uint ordsRva = U32(exp, 0x24);
            uint funcsRva = U32(exp, 0x1C);
            byte[]? names = Rd(h, baseAddr + namesRva, (int)(nFuncs * 4));
            byte[]? ords = Rd(h, baseAddr + ordsRva, (int)(nFuncs * 2));
            if (names == null || ords == null) continue;
            for (uint j = 0; j < nFuncs; j++)
            {
                uint nrva = U32(names, (int)(j * 4));
                byte[]? rawName = Rd(h, baseAddr + nrva, 64);
                if (rawName == null) continue;
                string s = Encoding.ASCII.GetString(rawName).Split('\0')[0];
                if (s != funcName) continue;
                ushort ord = BitConverter.ToUInt16(ords, (int)(j * 2));
                byte[]? frva = Rd(h, baseAddr + funcsRva + ord * 4u, 4);
                if (frva == null) continue;
                return baseAddr + U32(frva, 0);
            }
        }
        return 0;
    }

    private static List<uint> EnumThreads(int pid)
    {
        var ids = new List<uint>();
        IntPtr snap = CreateToolhelp32Snapshot(Th32CsSnapThread, (uint)pid);
        if (snap == IntPtr.Zero) return ids;
        try
        {
            var te = new ThreadEntry32 { dwSize = (uint)Marshal.SizeOf<ThreadEntry32>() };
            if (!Thread32First(snap, ref te)) return ids;
            do
            {
                if (te.th32OwnerProcessID == (uint)pid) ids.Add(te.th32ThreadID);
            } while (Thread32Next(snap, ref te));
        }
        finally { CloseHandle(snap); }
        return ids;
    }

    private void SuspendAll(bool doSuspend)
    {
        foreach (uint tid in EnumThreads(_pid))
        {
            IntPtr th = OpenThread(ThreadSuspendResume, false, tid);
            if (th == IntPtr.Zero) continue;
            try
            {
                if (doSuspend) SuspendThread(th); else ResumeThread(th);
            }
            finally { CloseHandle(th); }
        }
    }

    /// <summary>Minimal x86 assembler emitting the exact same 409-byte shellcode as spawn_hotkey_mcv.py::build().</summary>
    private sealed class Asm
    {
        private readonly uint _base;
        private readonly List<byte> _buf = new();
        private readonly Dictionary<string, uint> _labels = new();
        private readonly List<(int Off, string Name)> _fix = new();

        public Asm(uint page) => _base = page;
        public uint Pos => _base + (uint)_buf.Count;
        public void Label(string name) => _labels[name] = Pos;
        public void Emit(params byte[] b) => _buf.AddRange(b);
        public void Emit(byte b) => _buf.Add(b);
        public void PushImm(uint v) { Emit(0x68); Emit(U32Bytes(v)); }
        public void CallAbs(uint addr) { uint cur = Pos; Emit(0xE8); Emit(I32Bytes((int)(addr - (cur + 5)))); }
        public void Jmp(string name) { _fix.Add((_buf.Count + 1, name)); Emit(0xE9, 0, 0, 0, 0); }
        public void Jcc(byte cc, string name) { _fix.Add((_buf.Count + 2, name)); Emit(0x0F, (byte)(0x80 | cc), 0, 0, 0, 0); }
        public void MovEcxAbs(uint addr) { Emit(0x8B, 0x0D); Emit(U32Bytes(addr)); }
        public void MovEaxAbs(uint addr) { Emit(0xA1); Emit(U32Bytes(addr)); }
        public void MovAbsEax(uint addr) { Emit(0xA3); Emit(U32Bytes(addr)); }
        public void PushDwordAbs(uint addr) { Emit(0xFF, 0x35); Emit(U32Bytes(addr)); }
        public void CmpDwordAbs0(uint addr) { Emit(0x83, 0x3D); Emit(U32Bytes(addr)); Emit(0x00); }
        public void CmpByteAbsImm(uint addr, byte imm) { Emit(0x80, 0x3D); Emit(U32Bytes(addr)); Emit(imm); }
        public void MovByteAbsImm(uint addr, byte imm) { Emit(0xC6, 0x05); Emit(U32Bytes(addr)); Emit(imm); }
        public void IncDwordAbs(uint addr) { Emit(0xFF, 0x05); Emit(U32Bytes(addr)); }

        public byte[] Resolve()
        {
            foreach (var (off, name) in _fix)
            {
                int rel = (int)(_labels[name] - (_base + (uint)off + 4));
                var bytes = I32Bytes(rel);
                for (int i = 0; i < 4; i++) _buf[off + i] = bytes[i];
            }
            return _buf.ToArray();
        }
    }

    private static byte[] Build(uint page, uint api)
    {
        var a = new Asm(page);
        uint A = page + OFlag;
        a.Emit(0x9C, 0x60, 0xFC);              // pushfd ; pushad ; cld
        a.IncDwordAbs(page + OHits);

        for (int i = 0; i < 3; i++)
        {
            uint flag = A + (uint)i * 4;
            string up = $"up{i}";
            string? nxt = i < 2 ? $"key{i + 1}" : null;
            a.PushImm(Vks[i]);
            a.CallAbs(api);                    // GetAsyncKeyState (__stdcall)
            a.Emit(0x66, 0xA9, 0x00, 0x80);    // test ax,0x8000
            a.Jcc(0x4, up);                    // je up
            a.CmpByteAbsImm(flag, 0);
            a.Jcc(0x5, "done");                // jne done (still held)
            a.MovByteAbsImm(flag, 1);
            a.Emit(0xBE); a.Emit(U32Bytes(Hashes[i])); // mov esi, hash
            a.Jmp("spawn");
            a.Label(up);
            a.MovByteAbsImm(flag, 0);
            if (nxt != null) a.Label(nxt);
        }
        a.Jmp("done");

        a.Label("spawn");
        a.CmpDwordAbs0(GGl);
        a.Jcc(0x4, "done");
        a.MovEcxAbs(GTf);
        a.Emit(0x85, 0xC9);                    // test ecx,ecx
        a.Jcc(0x4, "done");
        a.Emit(0x56);                          // push esi (hash)
        a.CallAbs(FnFind);                     // eax = ThingTemplate* (ret 4)
        a.Emit(0x85, 0xC0);
        a.Jcc(0x4, "done");
        a.Emit(0x8B, 0xD8);                    // mov ebx,eax (tmpl)
        a.MovEcxAbs(GPl);
        a.Emit(0x85, 0xC9);
        a.Jcc(0x4, "done");
        a.Emit(0x8B, 0x49, 0x1C);              // mov ecx,[ecx+0x1c] -> m_localPlayer
        a.Emit(0x85, 0xC9);
        a.Jcc(0x4, "done");
        a.CallAbs(FnTeam);                     // eax = Team* (no stack args)
        a.PushImm(0);                          // forcedId
        a.PushImm(page + OInfo);               // &info20 (all zero)
        a.Emit(0x50);                          // push eax (team)
        a.Emit(0x53);                          // push ebx (tmpl)
        a.MovEcxAbs(GTf);
        a.CallAbs(FnNew);                      // eax = Object* (ret 0x10)
        a.Emit(0x85, 0xC0);
        a.Jcc(0x4, "done");
        a.Emit(0x8B, 0xF8);                    // mov edi,eax (obj)
        a.MovAbsEax(page + OLast);

        // dynamic look-at ground point from [TheTacticalView]+0xF0/F4/F8
        a.CmpByteAbsImm(page + ODyn, 0);
        a.Jcc(0x4, "no_dyn");
        a.MovEaxAbs(GView);
        a.Emit(0x85, 0xC0);
        a.Jcc(0x4, "no_dyn");
        foreach (var (src, dst) in new[] { (0xF0u, OCoord), (0xF4u, OCoord + 4), (0xF8u, OCoord + 8) })
        {
            a.Emit(0x8B, 0x90); a.Emit(U32Bytes(src));     // mov edx,[eax+src]
            a.Emit(0x89, 0x15); a.Emit(U32Bytes(page + dst)); // mov [page+dst],edx
        }
        a.Label("no_dyn");

        a.PushImm(page + OCoord);              // push &Coord3D
        a.Emit(0x8B, 0xCF);                    // mov ecx,edi
        a.CallAbs(FnSetPos);                   // ret 4
        a.PushDwordAbs(page + OAngle);
        a.Emit(0x8B, 0xCF);
        a.CallAbs(FnSetOri);                   // ret 4
        a.Emit(0x8B, 0xCF);
        a.CallAbs(FnCreated);                  // onCreated
        a.IncDwordAbs(page + OCount);

        a.Label("done");
        a.Emit(0x61, 0x9D);                    // popad ; popfd
        a.Emit(Orig);                          // replay 6 original bytes
        uint endPos = a.Pos;
        a.Emit(0xE9);
        a.Emit(I32Bytes((int)(HookRet - (endPos + 5))));
        return a.Resolve();
    }

    public void Install(int pid)
    {
        _pid = pid;
        _hProcess = OpenProcess(ProcessAllAccess, false, pid);
        if (_hProcess == IntPtr.Zero) throw new InvalidOperationException(Lang.T("mcvErrOpen", pid));
        try
        {
            uint api = FindApi(_hProcess, "user32.dll", "GetAsyncKeyState");
            if (api == 0) throw new InvalidOperationException(Lang.T("mcvErrApi"));

            byte[]? cur = Rd(_hProcess, HookAddr, 6);
            if (cur == null || !cur.AsSpan().SequenceEqual(Orig))
                throw new InvalidOperationException(Lang.T("mcvErrBytes"));

            _page = VirtualAllocEx(_hProcess, IntPtr.Zero, PageSize, MemCommit | MemReserve, PageExecuteRw);
            if (_page == IntPtr.Zero) throw new InvalidOperationException(Lang.T("mcvErrAlloc"));
            uint page = (uint)_page.ToInt64();

            byte[] code = Build(page, api);
            if (code.Length >= 0x800) throw new InvalidOperationException(Lang.T("mcvErrCode"));

            // default coordinate = W3DView look-at ground point, fallback to a sane value
            float[] coord = { 3036f, 1289f, 150f };
            try
            {
                byte[]? pview = Rd(_hProcess, GView, 4);
                byte[]? cd = pview != null ? Rd(_hProcess, U32(pview, 0) + 0xF0, 12) : null;
                if (cd != null)
                {
                    float x = BitConverter.ToSingle(cd, 0);
                    float y = BitConverter.ToSingle(cd, 4);
                    float z = BitConverter.ToSingle(cd, 8);
                    if (Math.Abs(x) < 1e6 && Math.Abs(y) < 1e6 && Math.Abs(z) < 1e6)
                        coord = new[] { x, y, z };
                }
            }
            catch { /* fallback coordinate */ }

            if (!Wr(_hProcess, page, code) ||
                !Wr(_hProcess, page + OFlag, new byte[0x100]) ||
                !Wr(_hProcess, page + OCoord, CoordBytes(coord)) ||
                !Wr(_hProcess, page + OAngle, BitConverter.GetBytes(0f)) ||
                !Wr(_hProcess, page + OInfo, new byte[20]) ||
                !Wr(_hProcess, page + ODyn, new byte[] { 1 }))
                throw new InvalidOperationException(Lang.T("mcvErrWrite"));

            byte[] jmp = new byte[5];
            jmp[0] = 0xE9;
            Array.Copy(I32Bytes((int)(page - (HookAddr + 5))), 0, jmp, 1, 4);
            SuspendAll(true);
            bool ok;
            try { ok = Wr(_hProcess, HookAddr, jmp); }
            finally { SuspendAll(false); }
            if (!ok) throw new InvalidOperationException(Lang.T("mcvErrHook"));

            _installed = true;
            _log(Lang.T("mcvInstalled", pid, api));
            _cts = new CancellationTokenSource();
            _ = MonitorAsync(_cts.Token);
        }
        catch
        {
            CleanupRemote();
            throw;
        }
    }

    private static byte[] CoordBytes(float[] c)
    {
        var b = new byte[12];
        Array.Copy(BitConverter.GetBytes(c[0]), 0, b, 0, 4);
        Array.Copy(BitConverter.GetBytes(c[1]), 0, b, 4, 4);
        Array.Copy(BitConverter.GetBytes(c[2]), 0, b, 8, 4);
        return b;
    }

    private async Task MonitorAsync(CancellationToken ct)
    {
        int lastCount = 0;
        double tLast = 0;
        string stopFile = Path.Combine(AppContext.BaseDirectory, "spawn_hotkey.stop");
        try
        {
            while (!ct.IsCancellationRequested)
            {
                byte[]? hits = Rd(_hProcess, (uint)_page.ToInt64() + OHits, 4);
                if (hits == null)
                {
                    _log(Lang.T("mcvExited"));
                    break;
                }
                await Task.Delay(200, ct);
                byte[]? cntBuf = Rd(_hProcess, (uint)_page.ToInt64() + OCount, 4);
                if (cntBuf == null) { _log(Lang.T("mcvExited")); break; }
                int c = BitConverter.ToInt32(cntBuf, 0);
                if (c != lastCount)
                {
                    lastCount = c;
                    byte[]? objBuf = Rd(_hProcess, (uint)_page.ToInt64() + OLast, 4);
                    uint obj = objBuf != null ? U32(objBuf, 0) : 0;
                    _log(Lang.T("mcvSpawned", c, obj));
                }
                double now = Environment.TickCount64 / 1000.0;
                if (now - tLast >= 2.0)
                {
                    tLast = now;
                    _log(Lang.T("mcvCalls", BitConverter.ToUInt32(hits, 0), c));
                }
                if (File.Exists(stopFile))
                {
                    try { File.Delete(stopFile); } catch { }
                    _log(Lang.T("mcvStop"));
                    break;
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { _log(Lang.T("mcvMonitorEnd", ex.Message)); }
        finally { Remove(); }
    }

    /// <summary>Explicit clean unhook (also called automatically when the game exits).</summary>
    public void Remove()
    {
        if (!_installed) { CleanupRemote(); return; }
        _installed = false;
        try
        {
            if (Rd(_hProcess, HookAddr, 6) == null)
            {
                _log(Lang.T("mcvRemovedExited"));
            }
            else
            {
                SuspendAll(true);
                try { Wr(_hProcess, HookAddr, Orig); }
                finally { SuspendAll(false); }
                _log(Lang.T("mcvRestored"));
            }
        }
        catch (Exception ex) { _log(Lang.T("mcvRemoveErr", ex.Message)); }
        finally { CleanupRemote(); }
    }

    private void CleanupRemote()
    {
        if (_page != IntPtr.Zero && _hProcess != IntPtr.Zero)
        {
            try { VirtualFreeEx(_hProcess, _page, 0, MemRelease); } catch { }
            _page = IntPtr.Zero;
        }
        if (_hProcess != IntPtr.Zero)
        {
            try { CloseHandle(_hProcess); } catch { }
            _hProcess = IntPtr.Zero;
        }
    }
}
