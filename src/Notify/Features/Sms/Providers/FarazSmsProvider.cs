using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace Notify.Features.Sms.Providers
{
    public class FarazSmsProvider(HttpClient httpClient, IConfiguration configuration) : ISmsProvider
    {
        public const string ProviderName = "FarazSmsProvider";
        public const string HttpClientName = "FarazSms";
        public const string BaseUrl = "https://api.farazsms.com";

        private static readonly JsonSerializerOptions SerializerOptions = new()
        {
            PropertyNamingPolicy = null,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        };

        public string Name => ProviderName;

        public async Task<string> SendAsync(string mobile, string message, CancellationToken cancellationToken)
        {
            var settings = GetSettings();
            var body = new FarazSimpleSmsRequest
            {
                Text = message,
                Recipients = [mobile],
                LineNumber = settings.lineNumber,
                NumberFormat = "english"
            };

            return await PostSendAsync("/ws/v1/sms/simple", body, settings.apiKey, cancellationToken);
        }

        public async Task<string> SendPatternAsync(
            string mobile,
            string patternCode,
            IReadOnlyDictionary<string, string> attributes,
            CancellationToken cancellationToken)
        {
            var settings = GetSettings();
            var body = new FarazPatternSmsRequest
            {
                Code = patternCode,
                Attributes = attributes,
                Recipient = mobile,
                LineNumber = settings.lineNumber,
                NumberFormat = "english"
            };

            return await PostSendAsync("/ws/v1/sms/pattern", body, settings.apiKey, cancellationToken);
        }

        public async Task<SmsTraceStatus> InquiryAsync(string referenceId, CancellationToken cancellationToken)
        {
            var settings = GetSettings();
            using var request = CreateRequest(HttpMethod.Get, $"/ws/v1/send_request/{referenceId}/items", settings.apiKey);
            using var response = await httpClient.SendAsync(request, cancellationToken);
            var payload = await response.Content.ReadAsStringAsync(cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                return SmsTraceStatus.RequiredInquiry;
            }

            using var document = JsonDocument.Parse(string.IsNullOrWhiteSpace(payload) ? "{}" : payload);
            var root = document.RootElement;
            if (!IsSuccess(root))
            {
                return SmsTraceStatus.RequiredInquiry;
            }

            if (!TryGetItems(root, out var items) || items.GetArrayLength() == 0)
            {
                return await InquirySendRequestAsync(referenceId, settings.apiKey, cancellationToken);
            }

            var status = items[0].TryGetProperty("status", out var statusElement)
                ? statusElement.GetString()
                : null;

            return MapItemStatus(status);
        }

        private async Task<SmsTraceStatus> InquirySendRequestAsync(
            string referenceId,
            string apiKey,
            CancellationToken cancellationToken)
        {
            using var request = CreateRequest(HttpMethod.Get, $"/ws/v1/send_request/{referenceId}", apiKey);
            using var response = await httpClient.SendAsync(request, cancellationToken);
            var payload = await response.Content.ReadAsStringAsync(cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                return SmsTraceStatus.RequiredInquiry;
            }

            using var document = JsonDocument.Parse(string.IsNullOrWhiteSpace(payload) ? "{}" : payload);
            var root = document.RootElement;
            if (!IsSuccess(root))
            {
                return SmsTraceStatus.Failed;
            }

            if (!root.TryGetProperty("data", out var data))
            {
                return SmsTraceStatus.RequiredInquiry;
            }

            JsonElement sendRequest = data;
            if (data.TryGetProperty("sendRequest", out var nested))
            {
                sendRequest = nested;
            }

            var status = sendRequest.TryGetProperty("status", out var statusElement)
                ? statusElement.GetString()
                : null;

            return MapRequestStatus(status);
        }

        private async Task<string> PostSendAsync(string path, object body, string apiKey, CancellationToken cancellationToken)
        {
            using var request = CreateRequest(HttpMethod.Post, path, apiKey);
            request.Content = JsonContent.Create(body, options: SerializerOptions);

            using var response = await httpClient.SendAsync(request, cancellationToken);
            var payload = await response.Content.ReadAsStringAsync(cancellationToken);

            if (!response.IsSuccessStatusCode || string.IsNullOrWhiteSpace(payload))
            {
                return string.Empty;
            }

            using var document = JsonDocument.Parse(payload);
            var root = document.RootElement;
            if (!IsSuccess(root) || !root.TryGetProperty("data", out var data))
            {
                return string.Empty;
            }

            if (!data.TryGetProperty("id", out var idElement))
            {
                return string.Empty;
            }

            return idElement.ValueKind switch
            {
                JsonValueKind.Number => idElement.GetRawText(),
                JsonValueKind.String => idElement.GetString() ?? string.Empty,
                _ => string.Empty
            };
        }

        private static HttpRequestMessage CreateRequest(HttpMethod method, string path, string apiKey)
        {
            var request = new HttpRequestMessage(method, $"{BaseUrl}{path}");
            request.Headers.TryAddWithoutValidation("Api-Key", apiKey);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            return request;
        }

        private FarazSmsConfiguration GetSettings()
        {
            var settings = configuration.Get<AppSettings>();
            if (settings?.Features?.Sms?.FarazSms is null)
            {
                throw new ArgumentNullException(nameof(settings), "Faraz SMS configuration is missing.");
            }

            var farazSms = settings.Features.Sms.FarazSms;
            if (string.IsNullOrWhiteSpace(farazSms.apiKey) || string.IsNullOrWhiteSpace(farazSms.lineNumber))
            {
                throw new ArgumentException("Faraz SMS apiKey and lineNumber are required.");
            }

            return farazSms;
        }

        private static bool IsSuccess(JsonElement root)
        {
            return root.TryGetProperty("status", out var status)
                && string.Equals(status.GetString(), "success", StringComparison.OrdinalIgnoreCase);
        }

        private static bool TryGetItems(JsonElement root, out JsonElement items)
        {
            items = default;
            if (!root.TryGetProperty("data", out var data))
            {
                return false;
            }

            if (data.ValueKind == JsonValueKind.Array)
            {
                items = data;
                return true;
            }

            if (data.TryGetProperty("data", out var nested) && nested.ValueKind == JsonValueKind.Array)
            {
                items = nested;
                return true;
            }

            return false;
        }

        private static SmsTraceStatus MapItemStatus(string? status) => status switch
        {
            "delivered" => SmsTraceStatus.Delivered,
            "send-failure" or "delivery-failure" or "system-error" or "blacklist" => SmsTraceStatus.Failed,
            _ => SmsTraceStatus.RequiredInquiry
        };

        private static SmsTraceStatus MapRequestStatus(string? status) => status switch
        {
            "rejected" or "failed" => SmsTraceStatus.Failed,
            _ => SmsTraceStatus.RequiredInquiry
        };

        private sealed class FarazSimpleSmsRequest
        {
            [JsonPropertyName("text")]
            public required string Text { get; set; }

            [JsonPropertyName("recipients")]
            public required string[] Recipients { get; set; }

            [JsonPropertyName("line_number")]
            public required string LineNumber { get; set; }

            [JsonPropertyName("number_format")]
            public required string NumberFormat { get; set; }
        }

        private sealed class FarazPatternSmsRequest
        {
            [JsonPropertyName("code")]
            public required string Code { get; set; }

            [JsonPropertyName("attributes")]
            public required IReadOnlyDictionary<string, string> Attributes { get; set; }

            [JsonPropertyName("recipient")]
            public required string Recipient { get; set; }

            [JsonPropertyName("line_number")]
            public required string LineNumber { get; set; }

            [JsonPropertyName("number_format")]
            public required string NumberFormat { get; set; }
        }
    }
}
