using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using EPM_Dashboard.Server.Domain;

namespace EPM_Dashboard.Server.Epm;

/// <summary>
/// Reads the CSV that Oracle's JOBCONSOLE_EXPORT job produces and maps its rows to <see cref="Job"/>.
/// Oracle documents the file only loosely (BOM, then an encrypted application id line, then headers),
/// so columns are matched by normalised header name and every row is also kept whole as JSON.
/// </summary>
public static class JobConsoleCsv
{
    /// <summary>The download is a ZIP holding the CSV; accept a bare CSV too.</summary>
    public static string ExtractCsv(byte[] bytes)
    {
        try
        {
            using var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
            var entry = zip.Entries
                .Where(e => e.Name.EndsWith(".csv", StringComparison.OrdinalIgnoreCase))
                .OrderBy(e => e.Name.Contains("error", StringComparison.OrdinalIgnoreCase)) // main file first
                .FirstOrDefault()
                ?? throw new InvalidDataException("The job console ZIP contains no .csv file.");
            using var reader = new StreamReader(entry.Open(), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            return reader.ReadToEnd();
        }
        catch (InvalidDataException) when (!(bytes.Length > 1 && bytes[0] == 'P' && bytes[1] == 'K'))
        {
            return Encoding.UTF8.GetString(bytes);
        }
    }

    /// <summary>Returns one header-to-value dictionary per data row.</summary>
    public static List<Dictionary<string, string>> Parse(string csv)
    {
        var records = ReadRecords(csv.TrimStart('﻿'));

        // First record is the quoted application id (a single field); the header row is the first wider one.
        var headerIndex = records.FindIndex(r => r.Count > 1);
        if (headerIndex < 0) return [];

        var headers = records[headerIndex].Select(h => h.Trim()).ToList();
        var rows = new List<Dictionary<string, string>>();
        foreach (var record in records.Skip(headerIndex + 1))
        {
            if (record.All(string.IsNullOrWhiteSpace)) continue;
            var row = new Dictionary<string, string>();
            for (var i = 0; i < headers.Count; i++)
                row[headers[i]] = i < record.Count ? record[i] : "";
            rows.Add(row);
        }
        return rows;
    }

    public static Job ToJob(
        string environment, string app, Dictionary<string, string> row,
        Dictionary<(string Type, string Name), string> definitions, bool runningOnly)
    {
        var jobName = Pick(row, "jobname", "name") ?? "(unnamed)";
        var jobType = Pick(row, "jobtype", "type") ?? "Unknown";
        var statusText = Pick(row, "runstatus", "status", "jobstatus", "descriptivestatus");
        // Prefer the epoch-millisecond columns ("Start Time(ms)"): the text timestamps carry no zone.
        var start = ParseMs(Pick(row, "starttimems")) ?? ParseTime(Pick(row, "starttime", "start", "startdate", "starttimestamp"));
        var end = ParseMs(Pick(row, "endtimems")) ?? ParseTime(Pick(row, "endtime", "end", "completiontime", "endtimestamp", "completed"));

        var id = Pick(row, "jobid", "id");
        if (string.IsNullOrWhiteSpace(id))
            id = StableId(environment, app, jobType, jobName, start?.ToString("O") ?? "");

        // When the export is filtered to "Processing", an unrecognised status text still means running.
        var status = EpmStatusMapper.Map(statusText);
        if (status == JobStatus.Unknown && runningOnly) status = JobStatus.Running;

        definitions.TryGetValue((jobType.ToLowerInvariant(), jobName.ToLowerInvariant()), out var definitionJson);

        return new Job(
            Id: id,
            Environment: environment,
            Application: app,
            Name: jobName,
            Type: jobType,
            Status: status,
            RawStatusCode: null,
            RawStatusText: statusText,
            StartTime: start,
            EndTime: end,
            User: Pick(row, "user", "username", "userid"),
            Details: Pick(row, "details", "errormessage", "message"),
            DefinitionJson: definitionJson,
            StatusJson: JsonSerializer.Serialize(row));
    }

    private static string? Pick(Dictionary<string, string> row, params string[] names)
    {
        foreach (var (header, value) in row)
        {
            var norm = new string(header.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
            if (names.Contains(norm) && !string.IsNullOrWhiteSpace(value)) return value.Trim();
        }
        return null;
    }

    private static DateTimeOffset? ParseMs(string? text) =>
        long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var ms) && ms > 0
            ? DateTimeOffset.FromUnixTimeMilliseconds(ms)
            : null;

    /// <summary>Console timestamps are in the pod's format; null when unrecognised (the raw row is kept in JSON).</summary>
    private static DateTimeOffset? ParseTime(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        if (DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var t)) return t;
        if (DateTimeOffset.TryParse(text, CultureInfo.CurrentCulture, DateTimeStyles.AssumeUniversal, out t)) return t;
        return null;
    }

    private static string StableId(params string[] parts) =>
        "c-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("|", parts))))[..24];

    /// <summary>Minimal RFC 4180 reader: quoted fields, doubled quotes, embedded commas and newlines.</summary>
    private static List<List<string>> ReadRecords(string text)
    {
        var records = new List<List<string>>();
        var record = new List<string>();
        var field = new StringBuilder();
        var inQuotes = false;

        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (inQuotes)
            {
                if (c == '"' && i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i++; }
                else if (c == '"') inQuotes = false;
                else field.Append(c);
            }
            else if (c == '"') inQuotes = true;
            else if (c == ',') { record.Add(field.ToString()); field.Clear(); }
            else if (c == '\n' || c == '\r')
            {
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                record.Add(field.ToString()); field.Clear();
                records.Add(record); record = [];
            }
            else field.Append(c);
        }

        if (field.Length > 0 || record.Count > 0) { record.Add(field.ToString()); records.Add(record); }
        return records;
    }
}
