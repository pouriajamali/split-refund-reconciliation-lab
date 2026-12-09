// Copyright (c) 2026 Pouria Jamali. SPDX-License-Identifier: MIT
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

if (args.Length is not (3 or 5) || args[0] != "reconcile" ||
    (args.Length == 5 && args[3] != "--html"))
{
    Console.Error.WriteLine("Usage: SplitRefund reconcile <intent.json> <psp.json> [--html <new-demo.html>]");
    return 1;
}

try
{
    var result = Reconciler.Run(Read<Intent>(args[1]), Read<ReportRow[]>(args[2]));
    var json = JsonSerializer.Serialize(result, JsonOptions());
    if (args.Length == 5)
    {
        using var template = Assembly.GetExecutingAssembly().GetManifestResourceStream("SplitRefund.Demo.html")!;
        using var reader = new StreamReader(template);
        var html = reader.ReadToEnd().Replace("/* REPORT_JSON */", json, StringComparison.Ordinal);
        using var file = new FileStream(args[4], FileMode.CreateNew, FileAccess.Write);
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

static T Read<T>(string path)
{
    const int inputLimit = 2 * 1024 * 1024;
    using var input = File.OpenRead(path);
    if (input.Length > inputLimit)
        throw new InvalidDataException("Input exceeds 2 MiB.");
    var bytes = new byte[(int)input.Length];
    input.ReadExactly(bytes);
    if (input.ReadByte() != -1)
        throw new InvalidDataException("Input changed while reading.");
    return JsonSerializer.Deserialize<T>(bytes, JsonOptions()) ??
        throw new InvalidDataException("Expected a JSON document.");
}

static JsonSerializerOptions JsonOptions() => new(JsonSerializerDefaults.Web)
{
    AllowDuplicateProperties = false,
    PropertyNameCaseInsensitive = false,
    NumberHandling = JsonNumberHandling.Strict,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    WriteIndented = true
};
