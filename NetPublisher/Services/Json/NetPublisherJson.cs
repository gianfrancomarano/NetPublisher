using System.Text.Json;
using System.Text.Json.Serialization;

namespace NetPublisher.Services.Json
{
    public static class NetPublisherJson
    {
        private static readonly JsonSerializerOptions PascalOptions = CreatePascalOptions();
        private static readonly JsonSerializerOptions SnapshotOptions = CreateSnapshotOptions();

        private static JsonSerializerOptions CreatePascalOptions()
        {
            return new JsonSerializerOptions
            {
                WriteIndented = true,
                PropertyNameCaseInsensitive = true,
                DefaultIgnoreCondition = JsonIgnoreCondition.Never
            };
        }

        private static JsonSerializerOptions CreateSnapshotOptions()
        {
            return new JsonSerializerOptions
            {
                WriteIndented = true,
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                PropertyNameCaseInsensitive = true
            };
        }

        public static string Serialize<T>(T value)
        {
            return JsonSerializer.Serialize(value, PascalOptions);
        }

        public static T Deserialize<T>(string json)
        {
            return JsonSerializer.Deserialize<T>(json, PascalOptions);
        }

        public static string SerializeSnapshot<T>(T value)
        {
            return JsonSerializer.Serialize(value, SnapshotOptions);
        }

        public static T DeserializeSnapshot<T>(string json)
        {
            return JsonSerializer.Deserialize<T>(json, SnapshotOptions);
        }
    }
}
