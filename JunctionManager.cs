using System;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace CnC3ModLoader;

internal sealed record OpResult(bool Ok, string Message);

internal static class JunctionManager
{
    public const string BackupSuffix = ".cnc3modloader.bak";

    public static bool IsJunction(string path)
    {
        if (!Directory.Exists(path)) return false;
        try
        {
            return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return false;
    }

    public static string? GetLinkTarget(string path)
    {
        try
        {
            return new DirectoryInfo(path).LinkTarget;
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return null;
    }

    public static string NormalizePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return "";
        var s = path.Trim().TrimEnd('\\', '/');
        if (s.StartsWith(@"\\?\", StringComparison.Ordinal))
            s = s.Substring(4);
        return s.ToLowerInvariant();
    }

    public static bool PointsTo(string linkPath, string expectedTarget)
    {
        var actual = NormalizePath(GetLinkTarget(linkPath));
        var expected = NormalizePath(expectedTarget);
        return actual.Length > 0 && actual == expected;
    }

    public static OpResult CreateJunction(string linkPath, string targetPath)
    {
        if (!Directory.Exists(targetPath))
            return new OpResult(false, "目标目录不存在：" + targetPath);

        if (IsJunction(linkPath))
        {
            if (PointsTo(linkPath, targetPath))
                return new OpResult(true, "映射已经处于启用状态，无需重复创建。");
            return new OpResult(false, "C 盘路径已是映射到其他位置的链接，为避免误操作已停止。请先手动检查：" + linkPath);
        }

        string? backupPath = null;
        if (Directory.Exists(linkPath))
        {
            var entries = Directory.GetFileSystemEntries(linkPath);
            if (entries.Length == 0)
            {
                try { Directory.Delete(linkPath, false); }
                catch (Exception ex) { return new OpResult(false, "删除空目录失败：" + ex.Message); }
            }
            else
            {
                backupPath = linkPath + BackupSuffix;
                if (Directory.Exists(backupPath))
                    return new OpResult(false, "原目录非空，且备份目录已存在，为防覆盖已停止：" + backupPath);
                try { Directory.Move(linkPath, backupPath); }
                catch (Exception ex) { return new OpResult(false, "备份原目录失败：" + ex.Message); }
            }
        }

        var cmd = "/c mklink /J " + Quote(linkPath) + " " + Quote(targetPath);
        var (code, output) = RunCmd(cmd);
        if (code != 0 || !IsJunction(linkPath) || !PointsTo(linkPath, targetPath))
        {
            // 回滚：删除可能残留的链接，恢复备份
            if (IsJunction(linkPath))
                RunCmd("/c rmdir " + Quote(linkPath));
            if (backupPath is not null && Directory.Exists(backupPath))
            {
                try { Directory.Move(backupPath, linkPath); } catch { }
            }
            return new OpResult(false, "创建目录联接失败（exit=" + code + "）：" + output.Trim());
        }

        return new OpResult(true, backupPath is null
            ? "映射已启用：" + linkPath + " -> " + targetPath
            : "映射已启用，原目录内容已备份至：" + backupPath);
    }

    public static OpResult RemoveJunction(string linkPath, string expectedTarget)
    {
        if (!IsJunction(linkPath))
            return new OpResult(false, "当前路径不是目录联接，未做改动：" + linkPath);

        if (!PointsTo(linkPath, expectedTarget))
            return new OpResult(false, "联接指向的目标与预期不符，为安全起见已停止：" + GetLinkTarget(linkPath));

        var (code, output) = RunCmd("/c rmdir " + Quote(linkPath));
        if (code != 0 || Directory.Exists(linkPath))
            return new OpResult(false, "删除目录联接失败（exit=" + code + "）：" + output.Trim());

        string backupPath = linkPath + BackupSuffix;
        bool restored = false;
        if (Directory.Exists(backupPath))
        {
            try
            {
                Directory.Move(backupPath, linkPath);
                restored = true;
            }
            catch (Exception ex)
            {
                return new OpResult(false, "联接已删除，但恢复原目录备份失败：" + ex.Message);
            }
        }

        return new OpResult(true, restored
            ? "映射已关闭，原目录内容已恢复：" + linkPath
            : "映射已关闭：" + linkPath + "（已恢复为空路径，不影响其他目录）");
    }

    private static (int Code, string Output) RunCmd(string arguments)
    {
        var psi = new ProcessStartInfo("cmd.exe", arguments)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.Default,
            StandardErrorEncoding = Encoding.Default
        };
        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("无法启动 cmd.exe");
        string stdout = proc.StandardOutput.ReadToEnd();
        string stderr = proc.StandardError.ReadToEnd();
        proc.WaitForExit();
        return (proc.ExitCode, stdout + stderr);
    }

    private static string Quote(string path)
    {
        return "\"" + path.Replace("\"", "\"\"") + "\"";
    }
}
