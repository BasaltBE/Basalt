using System.Text.Json;
using System.Text.Json.Serialization;

namespace BasaltBE.Basalt.Network.Login;

[JsonSourceGenerationOptions(
    GenerationMode = JsonSourceGenerationMode.Metadata,
    IncludeFields = true,
    PropertyNameCaseInsensitive = true,
    NumberHandling = JsonNumberHandling.AllowReadingFromString)]
[JsonSerializable(typeof(LoginIdentity))]
[JsonSerializable(typeof(ClientTokenHeader))]
[JsonSerializable(typeof(ClientData))]
[JsonSerializable(typeof(MultiplayerTokenHeader))]
[JsonSerializable(typeof(MultiplayerTokenPayload))]
[JsonSerializable(typeof(OpenIdMetadata))]
[JsonSerializable(typeof(OpenIdKeySet))]
internal sealed partial class LoginJsonContext : JsonSerializerContext;

internal static class LoginJson {
    internal static JsonSerializerOptions Options => LoginJsonContext.Default.Options;
}
