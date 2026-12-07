using System.Text.Json.Serialization;

namespace Erapkey.Core.Authorization.Responses
{
    public class TokenErrorResponse
    {
        [JsonPropertyName("error")]
        public string Error { get; set; }

        [JsonPropertyName("error_description")]
        public string ErrorDescription { get; set; }
    }
}
