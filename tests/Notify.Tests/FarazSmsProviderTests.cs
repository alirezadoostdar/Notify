using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Notify.Features.Sms;
using Notify.Features.Sms.Providers;
using Xunit;

namespace Notify.Tests
{
    public class FarazSmsProviderTests
    {
        private const string ApiKey = "test-api-key";
        private const string LineNumber = "90008361";
        private const string Mobile = "09120000000";

        [Fact]
        public void Name_IsFarazSmsProvider()
        {
            var provider = CreateProvider(new StubHttpMessageHandler());

            Assert.Equal("FarazSmsProvider", provider.Name);
        }

        [Fact]
        public async Task SendAsync_PostsSimpleSms_AndReturnsRequestId()
        {
            var handler = new StubHttpMessageHandler
            {
                Responder = _ => JsonResponse("""
                    {
                      "status": "success",
                      "message": "",
                      "data": { "id": 6976329, "type": "simple", "status": "in-queue" }
                    }
                    """)
            };
            var provider = CreateProvider(handler);

            var referenceId = await provider.SendAsync(Mobile, "hello from notify", CancellationToken.None);

            Assert.Equal("6976329", referenceId);
            Assert.NotNull(handler.LastRequest);
            Assert.Equal(HttpMethod.Post, handler.LastRequest!.Method);
            Assert.Equal("https://api.farazsms.com/ws/v1/sms/simple", handler.LastRequest.RequestUri!.ToString());
            Assert.Equal(ApiKey, handler.LastRequest.Headers.GetValues("Api-Key").Single());
            Assert.Contains("application/json", handler.LastRequest.Headers.Accept.ToString());
            Assert.Equal("application/json", handler.LastRequest.Content!.Headers.ContentType!.MediaType);

            using var body = JsonDocument.Parse(handler.LastBody!);
            Assert.Equal("hello from notify", body.RootElement.GetProperty("text").GetString());
            Assert.Equal(Mobile, body.RootElement.GetProperty("recipients")[0].GetString());
            Assert.Equal(LineNumber, body.RootElement.GetProperty("line_number").GetString());
            Assert.Equal("english", body.RootElement.GetProperty("number_format").GetString());
        }

        [Fact]
        public async Task SendPatternAsync_PostsPatternSms_AndReturnsRequestId()
        {
            var handler = new StubHttpMessageHandler
            {
                Responder = _ => JsonResponse("""
                    {
                      "status": "success",
                      "message": "",
                      "data": { "id": 42, "type": "pattern", "status": "in-queue" }
                    }
                    """)
            };
            var provider = CreateProvider(handler);

            var referenceId = await provider.SendPatternAsync(
                Mobile,
                "otp-pattern",
                new Dictionary<string, string> { ["var1"] = "123456" },
                CancellationToken.None);

            Assert.Equal("42", referenceId);
            Assert.Equal("https://api.farazsms.com/ws/v1/sms/pattern", handler.LastRequest!.RequestUri!.ToString());
            Assert.Equal(ApiKey, handler.LastRequest.Headers.GetValues("Api-Key").Single());

            using var body = JsonDocument.Parse(handler.LastBody!);
            Assert.Equal("otp-pattern", body.RootElement.GetProperty("code").GetString());
            Assert.Equal("123456", body.RootElement.GetProperty("attributes").GetProperty("var1").GetString());
            Assert.Equal(Mobile, body.RootElement.GetProperty("recipient").GetString());
            Assert.Equal(LineNumber, body.RootElement.GetProperty("line_number").GetString());
            Assert.Equal("english", body.RootElement.GetProperty("number_format").GetString());
        }

        [Fact]
        public async Task SendAsync_ReturnsEmpty_WhenApiReportsError()
        {
            var handler = new StubHttpMessageHandler
            {
                Responder = _ => JsonResponse("""
                    { "status": "error", "message": "invalid api key", "data": {} }
                    """)
            };
            var provider = CreateProvider(handler);

            var referenceId = await provider.SendAsync(Mobile, "hello", CancellationToken.None);

            Assert.Equal(string.Empty, referenceId);
        }

        [Fact]
        public async Task SendAsync_ReturnsEmpty_WhenHttpCallFails()
        {
            var handler = new StubHttpMessageHandler
            {
                Responder = _ => new HttpResponseMessage(HttpStatusCode.Unauthorized)
                {
                    Content = new StringContent("{}", Encoding.UTF8, "application/json")
                }
            };
            var provider = CreateProvider(handler);

            var referenceId = await provider.SendAsync(Mobile, "hello", CancellationToken.None);

            Assert.Equal(string.Empty, referenceId);
        }

        [Theory]
        [InlineData("delivered", SmsTraceStatus.Delivered)]
        [InlineData("send-failure", SmsTraceStatus.Failed)]
        [InlineData("delivery-failure", SmsTraceStatus.Failed)]
        [InlineData("in-queue", SmsTraceStatus.RequiredInquiry)]
        [InlineData("sent", SmsTraceStatus.RequiredInquiry)]
        public async Task InquiryAsync_MapsRecipientDeliveryStatus(string itemStatus, SmsTraceStatus expected)
        {
            var handler = new StubHttpMessageHandler
            {
                Responder = _ => JsonResponse($$"""
                    {
                      "status": "success",
                      "message": "",
                      "data": {
                        "data": [
                          { "id": 11, "destination": "{{Mobile}}", "status": "{{itemStatus}}" }
                        ]
                      }
                    }
                    """)
            };
            var provider = CreateProvider(handler);

            var status = await provider.InquiryAsync("6976329", CancellationToken.None);

            Assert.Equal(expected, status);
            Assert.Equal(HttpMethod.Get, handler.LastRequest!.Method);
            Assert.Equal("https://api.farazsms.com/ws/v1/send_request/6976329/items", handler.LastRequest.RequestUri!.ToString());
            Assert.Equal(ApiKey, handler.LastRequest.Headers.GetValues("Api-Key").Single());
        }

        [Fact]
        public async Task SendAsync_Throws_WhenConfigurationIsMissing()
        {
            var configuration = new ConfigurationBuilder().AddInMemoryCollection().Build();
            var provider = new FarazSmsProvider(new HttpClient(new StubHttpMessageHandler()), configuration);

            await Assert.ThrowsAsync<ArgumentNullException>(() =>
                provider.SendAsync(Mobile, "hello", CancellationToken.None));
        }

        private static FarazSmsProvider CreateProvider(StubHttpMessageHandler handler)
        {
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Features:Sms:FarazSms:apiKey"] = ApiKey,
                    ["Features:Sms:FarazSms:lineNumber"] = LineNumber
                })
                .Build();

            return new FarazSmsProvider(new HttpClient(handler), configuration);
        }

        private static HttpResponseMessage JsonResponse(string json) => new(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };

        private sealed class StubHttpMessageHandler : HttpMessageHandler
        {
            public HttpRequestMessage? LastRequest { get; private set; }
            public string? LastBody { get; private set; }
            public Func<HttpRequestMessage, HttpResponseMessage> Responder { get; set; } =
                _ => new HttpResponseMessage(HttpStatusCode.OK);

            protected override async Task<HttpResponseMessage> SendAsync(
                HttpRequestMessage request,
                CancellationToken cancellationToken)
            {
                LastRequest = request;
                if (request.Content is not null)
                {
                    LastBody = await request.Content.ReadAsStringAsync(cancellationToken);
                }

                return Responder(request);
            }
        }
    }
}
