// Copyright (c) 2026 Pouria Jamali. SPDX-License-Identifier: MIT
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using SplitRefund;

var version = Assembly.GetExecutingAssembly().GetName().Version!.ToString(3);
if (args is ["--version"])
{
    Console.WriteLine(version);
    return 0;
}

if (args.Length is not (3 or 5 or 7) || args[0] != "reconcile")
{
    Console.Error.WriteLine("Usage: SplitRefund reconcile <intent.json> <psp.json> [--as-of <UTC timestamp>] [--html <new-demo.html>]");
    return 1;
}

try
{
    string? htmlPath = null;
    TimeProvider? clock = null;
    for (int i = 3; i < args.Length; i += 2)
    {
        switch (args[i])
        {
            case "--as-of" when clock is null:
                clock = new SnapshotClock(UtcTimestamp.Parse(args[i + 1]));
                break;
            case "--html" when htmlPath is null:
                htmlPath = args[i + 1];
                break;
            default:
                throw new InvalidDataException("Unknown or repeated option.");
        }
    }
    var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
    {
        AllowDuplicateProperties = false,
        PropertyNameCaseInsensitive = false,
        NumberHandling = JsonNumberHandling.Strict,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        WriteIndented = true,
        Converters = { new UtcTimestamp() }
    };
    var result = Reconciler.Run(Read<Intent>(args[1], options), Read<ReportRow[]>(args[2], options), clock);
    var json = JsonSerializer.Serialize(result, options);
    if (htmlPath is not null)
    {
        using var template = Assembly.GetExecutingAssembly().GetManifestResourceStream("SplitRefund.Demo.html")!;
        using var reader = new StreamReader(template);
        var html = reader.ReadToEnd().Replace("/* REPORT_JSON */", json, StringComparison.Ordinal);
        using var file = new FileStream(htmlPath, FileMode.CreateNew, FileAccess.Write);
        using var output = new StreamWriter(file);
        output.Write(html);
    }

    Console.WriteLine(json);
    return result.Status switch { "matched" => 0, "differences" => 2, _ => 1 };
}
catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or ArgumentException)
{
    Console.Error.WriteLine($"Input or output error. {error.Message}");
    return 1;
}

static T Read<T>(string path, JsonSerializerOptions options)
{
    const int inputLimit = 2 * 1024 * 1024;
    using var input = File.OpenRead(path);
    if (input.Length > inputLimit)
        throw new InvalidDataException("Input exceeds 2 MiB.");
    var bytes = new byte[(int)input.Length];
    input.ReadExactly(bytes);
    if (input.ReadByte() != -1)
        throw new InvalidDataException("Input changed while reading.");
    return JsonSerializer.Deserialize<T>(bytes, options) ??
        throw new InvalidDataException("Expected a JSON document.");
}

file sealed class SnapshotClock(DateTimeOffset utc) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => utc;
}

file sealed class UtcTimestamp : JsonConverter<DateTimeOffset>
{
    private static readonly string[] Formats = Enumerable.Range(1, 7)
        .Select(digits => "yyyy-MM-dd'T'HH:mm:ss." + new string('f', digits) + "K")
        .Prepend("yyyy-MM-dd'T'HH:mm:ssK").ToArray();

    internal static DateTimeOffset Parse(string? text)
    {
        if (text is null || !(text.EndsWith('Z') || text.EndsWith("+00:00", StringComparison.Ordinal)) ||
            !DateTimeOffset.TryParseExact(text, Formats, CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var value) || value.Offset != TimeSpan.Zero)
            throw new InvalidDataException("Expected an ISO timestamp with Z or +00:00.");
        return value;
    }

    public override DateTimeOffset Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
        reader.TokenType == JsonTokenType.String ? Parse(reader.GetString()) : throw new JsonException("Expected a timestamp string.");

    public override void Write(Utf8JsonWriter writer, DateTimeOffset value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.UtcDateTime);
}
