using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Abstractions;
using System.Linq;
using System.Text;
using MsfsModOrganizer.Models;

namespace MsfsModOrganizer.Services
{
    /// <summary>
    /// Exports installed addon inventories to CSV (UTF-8 BOM for Excel) or GitHub-flavored Markdown tables.
    /// </summary>
    public static class ModListExporter
    {
        public static int ExportToCsv(IEnumerable<Mod> mods, string filePath, IFileSystem? fileSystem = null)
        {
            var fs = fileSystem ?? new FileSystem();
            var list = mods.ToList();
            var sb = new StringBuilder();

            sb.AppendLine("Name,Title,SimVersion,Version,Category,ICAO,Author,SizeBytes,FormattedSize,UsedByCount,Status,Path");

            foreach (var m in list)
            {
                sb.Append(EscapeCsv(m.Name)).Append(',')
                  .Append(EscapeCsv(m.Title)).Append(',')
                  .Append(EscapeCsv(m.SimVersion)).Append(',')
                  .Append(EscapeCsv(m.PackageVersion)).Append(',')
                  .Append(EscapeCsv(m.Category)).Append(',')
                  .Append(EscapeCsv(m.PrimaryAirportCode)).Append(',')
                  .Append(EscapeCsv(m.Creator)).Append(',')
                  .Append(m.TotalPackageSizeBytes.ToString(CultureInfo.InvariantCulture)).Append(',')
                  .Append(EscapeCsv(m.FormattedSize)).Append(',')
                  .Append(m.RequiredByMods.Count.ToString(CultureInfo.InvariantCulture)).Append(',')
                  .Append(EscapeCsv(m.StatusSummary)).Append(',')
                  .AppendLine(EscapeCsv(m.Path));
            }

            EnsureParentDir(fs, filePath);
            fs.File.WriteAllText(filePath, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            return list.Count;
        }

        public static int ExportToMarkdown(IEnumerable<Mod> mods, string filePath, IFileSystem? fileSystem = null)
        {
            var fs = fileSystem ?? new FileSystem();
            var list = mods.ToList();
            double totalGb = list.Sum(m => m.TotalPackageSizeBytes) / (1024.0 * 1024.0 * 1024.0);

            var sb = new StringBuilder();
            sb.AppendLine("# HangarSort — Installed Addons Report");
            sb.AppendLine();
            sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
                $"- **Generated**: {DateTime.Now:yyyy-MM-dd HH:mm}"));
            sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
                $"- **Total Addons**: {list.Count} ({totalGb:0.00} GB)"));
            sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
                $"- **Breakdown**: Scenery: {list.Count(m => m.Category == "scenery")} | Aircraft: {list.Count(m => m.Category == "aircraft")} | Liveries: {list.Count(m => m.Category == "livery")} | Libraries: {list.Count(m => m.Category == "library")}"));
            sb.AppendLine();
            sb.AppendLine("| Name | Sim | Version | Type | ICAO | Author | Size | Status |");
            sb.AppendLine("| :--- | :---: | :---: | :---: | :---: | :--- | ---: | :--- |");

            foreach (var m in list)
            {
                sb.Append("| ").Append(EscapeMd(m.Name))
                  .Append(" | ").Append(EscapeMd(m.SimVersion))
                  .Append(" | ").Append(EscapeMd(m.PackageVersion))
                  .Append(" | ").Append(EscapeMd(m.Category))
                  .Append(" | ").Append(EscapeMd(m.PrimaryAirportCode))
                  .Append(" | ").Append(EscapeMd(m.Creator))
                  .Append(" | ").Append(EscapeMd(string.IsNullOrEmpty(m.FormattedSize) ? "-" : m.FormattedSize))
                  .Append(" | ").Append(EscapeMd(m.StatusSummary))
                  .AppendLine(" |");
            }

            EnsureParentDir(fs, filePath);
            fs.File.WriteAllText(filePath, sb.ToString(), Encoding.UTF8);
            return list.Count;
        }

        private static void EnsureParentDir(IFileSystem fs, string filePath)
        {
            var dir = fs.Path.GetDirectoryName(filePath);
            if (!string.IsNullOrEmpty(dir) && !fs.Directory.Exists(dir))
            {
                fs.Directory.CreateDirectory(dir);
            }
        }

        private static string EscapeCsv(string? value)
        {
            if (string.IsNullOrEmpty(value)) return string.Empty;
            if (value.Contains('"') || value.Contains(',') || value.Contains('\n') || value.Contains('\r'))
            {
                return $"\"{value.Replace("\"", "\"\"")}\"";
            }
            return value;
        }

        private static string EscapeMd(string? value)
        {
            if (string.IsNullOrEmpty(value)) return string.Empty;
            return value.Replace("|", "\\|").Replace("\r", " ").Replace("\n", " ");
        }
    }
}
