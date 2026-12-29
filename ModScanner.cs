using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace CnC3ModLoader;

internal sealed class ModEntry
{
    public required string Folder { get; set; }
    public required string SkuDefPath { get; set; }
    public string SkuDefName => Path.GetFileName(SkuDefPath);
    public string DisplayName { get; set; } = "";
    public string ModGameVersion { get; set; } = "-";
    public int BigCount { get; set; }
    public long TotalBytes { get; set; }

    public string SizeText
    {
        get
        {
            if (TotalBytes >= 1024L * 1024 * 1024)
                return $"{TotalBytes / (1024.0 * 1024 * 1024):0.00} GB";
            if (TotalBytes >= 1024L * 1024)
                return $"{TotalBytes / (1024.0 * 1024):0.0} MB";
            return $"{TotalBytes / 1024.0:0.0} KB";
        }
    }
}

internal static class ModScanner
{
    public static List<ModEntry> Scan(string gameDir, string modsDir)
    {
        var result = new List<ModEntry>();
        if (Directory.Exists(gameDir))
        {
            foreach (var cnFile in Directory.EnumerateFiles(gameDir, "*_CN.skudef", SearchOption.TopDirectoryOnly))
            {
                var refs = ReadBigRefs(cnFile);
                long cnSize = 0;
                foreach (var r in refs)
                {
                    var full = Path.Combine(gameDir, r);
                    try { if (File.Exists(full)) cnSize += new FileInfo(full).Length; }
                    catch (IOException) { }
                }
                result.Add(new ModEntry
                {
                    Folder = gameDir,
                    SkuDefPath = cnFile,
                    DisplayName = Path.GetFileNameWithoutExtension(cnFile),
                    ModGameVersion = "1.9",
                    BigCount = refs.Count,
                    TotalBytes = cnSize
                });
            }
        }
        if (!Directory.Exists(modsDir))
            return result;

        var dirs = new List<string> { modsDir };
        try
        {
            dirs.AddRange(Directory.EnumerateDirectories(modsDir)
                .Where(d => !IsReparsePoint(d)));
        }
        catch (IOException)
        {
            // 忽略无法枚举的目录
        }

        foreach (var dir in dirs)
        {
            string[] skudefs;
            try
            {
                skudefs = Directory.EnumerateFiles(dir, "*.skudef", SearchOption.TopDirectoryOnly)
                    .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                    .ToArray();
            }
            catch (IOException)
            {
                continue;
            }

            if (skudefs.Length == 0)
                continue;

            var bigFiles = Directory.EnumerateFiles(dir, "*.big", SearchOption.TopDirectoryOnly).ToArray();
            long size = 0;
            foreach (var f in bigFiles)
            {
                try { size += new FileInfo(f).Length; } catch (IOException) { }
            }

            bool isRoot = string.Equals(dir, modsDir, StringComparison.OrdinalIgnoreCase);
            foreach (var skudef in skudefs)
            {
                string baseName = Path.GetFileNameWithoutExtension(skudef);
                bool isChinese = baseName.EndsWith("_CN", StringComparison.OrdinalIgnoreCase);
                result.Add(new ModEntry
                {
                    Folder = dir,
                    SkuDefPath = skudef,
                    DisplayName = (isRoot || isChinese) ? baseName : Path.GetFileName(dir),
                    ModGameVersion = ReadModGameVersion(skudef),
                    BigCount = bigFiles.Length,
                    TotalBytes = size
                });
            }
        }

        return result.OrderBy(m => m.DisplayName, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static string ReadModGameVersion(string skudefPath)
    {
        try
        {
            using var reader = new StreamReader(skudefPath);
            for (int i = 0; i < 10 && !reader.EndOfStream; i++)
            {
                var line = reader.ReadLine();
                if (line is null) break;
                var m = Regex.Match(line, @"^\s*mod-game\s+(\S+)", RegexOptions.IgnoreCase);
                if (m.Success) return m.Groups[1].Value;
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return "-";
    }

    private static List<string> ReadBigRefs(string skudefPath)
    {
        var list = new List<string>();
        try
        {
            foreach (var line in File.ReadAllLines(skudefPath))
            {
                var m = Regex.Match(line, @"^\s*add-big\s+(.+?)\s*$", RegexOptions.IgnoreCase);
                if (m.Success) list.Add(m.Groups[1].Value.Trim());
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return list;
    }

    private static bool IsReparsePoint(string path)
    {
        try
        {
            return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return false;
    }
}
