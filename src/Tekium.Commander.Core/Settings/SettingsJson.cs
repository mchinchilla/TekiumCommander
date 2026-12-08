using System.Text.Json;
using System.Text.Json.Serialization;

namespace Tekium.Commander.Core.Settings;

/// <summary>Source-generated reader and writer for settings.json: no reflection-based serialization.</summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true,
    WriteIndented = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(SettingsDocument))]
[JsonSerializable(typeof(bool))]
[JsonSerializable(typeof(string[]))]
[JsonSerializable(typeof(TabsDocument))]
[JsonSerializable(typeof(WindowDocument))]
[JsonSerializable(typeof(ConnectionDocument[]))]
[JsonSerializable(typeof(FavoriteDocument[]))]
internal sealed partial class SettingsJson : JsonSerializerContext;
