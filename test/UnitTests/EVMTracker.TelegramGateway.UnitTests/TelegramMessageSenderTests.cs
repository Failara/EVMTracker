using System.Net;
using System.Text;
using System.Text.Json;
using EVMTracker.TelegramGateway.Infrastructure.Telegram;
using Telegram.Bot;

namespace EVMTracker.TelegramGateway.UnitTests;

public sealed class TelegramMessageSenderTests
{
    [Fact]
    public async Task AlertsDisablePreviewsWithoutRemovingExplorerLinks()
    {
        using var handler = new RecordingHandler();
        using var http = new HttpClient(handler);
        var bot = new TelegramBotClient("12345:UnitTestToken", http);
        var sender = new TelegramMessageSender(bot);
        const string message = "<a href=\"https://bscscan.com/tx/0xabc\">Tx hash</a>";

        var result = await sender.SendAsync(84, message, "HTML", CancellationToken.None);

        Assert.True(result.Succeeded);
        using JsonDocument request = JsonDocument.Parse(handler.Body!);
        Assert.True(request.RootElement.GetProperty("link_preview_options").GetProperty("is_disabled").GetBoolean());
        Assert.Equal(message, request.RootElement.GetProperty("text").GetString());
    }

    private sealed class RecordingHandler : HttpMessageHandler
    {
        public string? Body { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Body = await request.Content!.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """{"ok":true,"result":{"message_id":123,"date":1700000000,"chat":{"id":84,"type":"private"},"text":"Alert"}}""",
                    Encoding.UTF8, "application/json"),
            };
        }
    }
}
