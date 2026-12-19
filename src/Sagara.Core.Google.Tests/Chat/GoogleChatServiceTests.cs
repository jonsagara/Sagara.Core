using System.Net;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Sagara.Core.Google.Chat;

namespace Sagara.Core.Google.Tests.Chat;

public class GoogleChatServiceTests
{
    private const string WebhookUrl = "https://chat.googleapis.com/v1/spaces/x/messages?key=y&token=z";

    [Fact]
    public async Task SendMessageAsync_BodyOnly_SendsTextOnlyPayload()
    {
        var handler = new CapturingHttpMessageHandler(HttpStatusCode.OK);
        var service = CreateService(handler);

        await service.SendMessageAsync(WebhookUrl, "hello", cancellationToken: TestContext.Current.CancellationToken);

        var json = await handler.GetRequestJsonAsync();

        Assert.Equal("hello", json.GetProperty("text").GetString());
        Assert.False(json.TryGetProperty("cardsV2", out _));
    }

    [Fact]
    public async Task SendMessageAsync_ConvertBodyToClassicMarkup_Default_ConvertsBodyAndOmitsMarkupSyntax()
    {
        var handler = new CapturingHttpMessageHandler(HttpStatusCode.OK);
        var service = CreateService(handler);

        await service.SendMessageAsync(WebhookUrl, "The **prod** deploy failed. See [logs](https://example.com).", cancellationToken: TestContext.Current.CancellationToken);

        var json = await handler.GetRequestJsonAsync();

        Assert.Equal("The *prod* deploy failed. See <https://example.com|logs>.", json.GetProperty("text").GetString());
        Assert.False(json.TryGetProperty("markup_syntax", out _));
    }

    [Fact]
    public async Task SendMessageAsync_ConvertBodyToClassicMarkupDisabled_SendsBodyVerbatimWithMarkdownMarkupSyntax()
    {
        var handler = new CapturingHttpMessageHandler(HttpStatusCode.OK);
        var service = CreateService(handler, options: new GoogleChatServiceOptions { ConvertBodyToClassicMarkup = false });

        await service.SendMessageAsync(WebhookUrl, "The **prod** deploy failed.", cancellationToken: TestContext.Current.CancellationToken);

        var json = await handler.GetRequestJsonAsync();

        Assert.Equal("The **prod** deploy failed.", json.GetProperty("text").GetString());
        Assert.Equal("MARKUP_SYNTAX_MARKDOWN", json.GetProperty("markup_syntax").GetString());
    }

    [Fact]
    public async Task SendMessageAsync_Cards_EmitsAlertPrefixedTitleTextParagraphAndButtonWidgets()
    {
        var handler = new CapturingHttpMessageHandler(HttpStatusCode.OK);
        var service = CreateService(handler);

        var card = new GoogleChatCardV2(Title: "Deploy failed")
        {
            Subtitle = "prod",
            AlertLevel = GoogleChatAlertLevel.Error,
            TextParagraphMarkdowns = ["more **info**"],
            Buttons = [new GoogleChatButton("View logs", "https://example.com/logs")],
        };

        await service.SendMessageAsync(
            WebhookUrl,
            "hello",
            cards: [card],
            cancellationToken: TestContext.Current.CancellationToken);

        var json = await handler.GetRequestJsonAsync();

        var cardElement = json.GetProperty("cardsV2").EnumerateArray().First().GetProperty("card");
        Assert.Equal("🔴 Deploy failed", cardElement.GetProperty("header").GetProperty("title").GetString());
        Assert.Equal("prod", cardElement.GetProperty("header").GetProperty("subtitle").GetString());

        var widgets = cardElement.GetProperty("sections").EnumerateArray().First()
            .GetProperty("widgets").EnumerateArray().ToList();

        Assert.Equal(2, widgets.Count); // text paragraph widget + button list
        Assert.Contains("more **info**", widgets[0].GetProperty("textParagraph").GetProperty("text").GetString(), StringComparison.Ordinal);
        Assert.True(widgets[1].TryGetProperty("buttonList", out _));
    }

    [Fact]
    public async Task SendMessageAsync_Cards_ConvertBodyToClassicMarkup_LeavesCardTextParagraphMarkdownUntouched()
    {
        var handler = new CapturingHttpMessageHandler(HttpStatusCode.OK);
        var service = CreateService(handler); // ConvertBodyToClassicMarkup defaults to true

        var card = new GoogleChatCardV2(Title: "Report")
        {
            TextParagraphMarkdowns = ["more **info** and a [link](https://example.com)"],
        };

        await service.SendMessageAsync(
            WebhookUrl,
            "body with **bold**",
            cards: [card],
            cancellationToken: TestContext.Current.CancellationToken);

        var json = await handler.GetRequestJsonAsync();

        // Body is converted...
        Assert.Equal("body with *bold*", json.GetProperty("text").GetString());

        // ...but the card text paragraph keeps its Markdown and MARKDOWN text syntax.
        var widget = json.GetProperty("cardsV2").EnumerateArray().First()
            .GetProperty("card").GetProperty("sections").EnumerateArray().First()
            .GetProperty("widgets").EnumerateArray().First().GetProperty("textParagraph");

        Assert.Equal("more **info** and a [link](https://example.com)", widget.GetProperty("text").GetString());
        Assert.Equal("MARKDOWN", widget.GetProperty("textSyntax").GetString());
    }

    [Fact]
    public async Task SendMessageAsync_MentionAllUsers_ConvertBodyToClassicMarkup_AppendsClassicMentionAll()
    {
        var handler = new CapturingHttpMessageHandler(HttpStatusCode.OK);
        var service = CreateService(handler); // ConvertBodyToClassicMarkup defaults to true

        await service.SendMessageAsync(
            WebhookUrl,
            "hello",
            mentionAllUsers: true,
            cancellationToken: TestContext.Current.CancellationToken);

        var json = await handler.GetRequestJsonAsync();
        var text = json.GetProperty("text").GetString();

        Assert.Contains("<users/all>", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SendMessageAsync_MentionAllUsers_ConvertBodyToClassicMarkupDisabled_AppendsMentionAllChip()
    {
        var handler = new CapturingHttpMessageHandler(HttpStatusCode.OK);
        var service = CreateService(handler, options: new GoogleChatServiceOptions { ConvertBodyToClassicMarkup = false });

        await service.SendMessageAsync(
            WebhookUrl,
            "hello",
            mentionAllUsers: true,
            cancellationToken: TestContext.Current.CancellationToken);

        var json = await handler.GetRequestJsonAsync();
        var text = json.GetProperty("text").GetString();

        Assert.Contains("""<chat-user data-user="users/all">""", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SendMessageAsync_MentionUsers_ConvertBodyToClassicMarkup_AppendsClassicIdMentions()
    {
        var handler = new CapturingHttpMessageHandler(HttpStatusCode.OK);
        var service = CreateService(handler); // ConvertBodyToClassicMarkup defaults to true

        await service.SendMessageAsync(
            WebhookUrl,
            "hello",
            mentionUsers: [new GoogleWorkspaceUser(Id: "111", Email: "jon@example.com"), new GoogleWorkspaceUser(Id: "222", Email: "jane@example.com")],
            cancellationToken: TestContext.Current.CancellationToken);

        var json = await handler.GetRequestJsonAsync();
        var text = json.GetProperty("text").GetString();

        Assert.Contains("<users/111>", text, StringComparison.Ordinal);
        Assert.Contains("<users/222>", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SendMessageAsync_MentionUsers_ConvertBodyToClassicMarkupDisabled_DefaultIdStyle_AppendsMentionChips()
    {
        var handler = new CapturingHttpMessageHandler(HttpStatusCode.OK);
        var service = CreateService(handler, options: new GoogleChatServiceOptions { ConvertBodyToClassicMarkup = false });

        await service.SendMessageAsync(
            WebhookUrl,
            "hello",
            mentionUsers: [new GoogleWorkspaceUser(Id: "111", Email: "jon@example.com"), new GoogleWorkspaceUser(Id: "222", Email: "jane@example.com")],
            cancellationToken: TestContext.Current.CancellationToken);

        var json = await handler.GetRequestJsonAsync();
        var text = json.GetProperty("text").GetString();

        Assert.Contains("""<chat-user data-user="users/111">""", text, StringComparison.Ordinal);
        Assert.Contains("""<chat-user data-user="users/222">""", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SendMessageAsync_MentionUsers_ConvertBodyToClassicMarkupDisabled_EmailStyle_AppendsMentionChips()
    {
        var handler = new CapturingHttpMessageHandler(HttpStatusCode.OK);
        var service = CreateService(handler, options: new GoogleChatServiceOptions
        {
            MentionStyle = GoogleChatMentionStyle.Email,
            ConvertBodyToClassicMarkup = false,
        });

        await service.SendMessageAsync(
            WebhookUrl,
            "hello",
            mentionUsers: [new GoogleWorkspaceUser(Id: "111", Email: "jon@example.com"), new GoogleWorkspaceUser(Id: "222", Email: "jane@example.com")],
            cancellationToken: TestContext.Current.CancellationToken);

        var json = await handler.GetRequestJsonAsync();
        var text = json.GetProperty("text").GetString();

        Assert.Contains("""<chat-user data-email="jon@example.com">""", text, StringComparison.Ordinal);
        Assert.Contains("""<chat-user data-email="jane@example.com">""", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SendMessageAsync_MentionUsers_EmailStyleWithConvertBodyToClassicMarkup_FallsBackToClassicIdMentions()
    {
        var handler = new CapturingHttpMessageHandler(HttpStatusCode.OK);
        var service = CreateService(handler, options: new GoogleChatServiceOptions
        {
            MentionStyle = GoogleChatMentionStyle.Email,
            ConvertBodyToClassicMarkup = true,
        });

        await service.SendMessageAsync(
            WebhookUrl,
            "hello",
            mentionUsers: [new GoogleWorkspaceUser(Id: "111", Email: "jon@example.com"), new GoogleWorkspaceUser(Id: "222", Email: "jane@example.com")],
            cancellationToken: TestContext.Current.CancellationToken);

        var json = await handler.GetRequestJsonAsync();
        var text = json.GetProperty("text").GetString();

        // Classic markup has no email-mention form, so it falls back to mentioning by ID.
        Assert.Contains("<users/111>", text, StringComparison.Ordinal);
        Assert.Contains("<users/222>", text, StringComparison.Ordinal);
        Assert.DoesNotContain("jon@example.com", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SendMessageAsync_NonSuccessStatusCode_LogsErrorAndDoesNotThrow()
    {
        var handler = new CapturingHttpMessageHandler(HttpStatusCode.BadRequest);
        var logger = new RecordingLogger<GoogleChatService>();
        var service = CreateService(handler, logger);

        await service.SendMessageAsync(WebhookUrl, "hello", cancellationToken: TestContext.Current.CancellationToken);

        var logEntry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Error, logEntry.LogLevel);
        Assert.Contains("Request to Google Chat API failed", logEntry.Message, StringComparison.Ordinal);
        Assert.Contains("BadRequest", logEntry.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SendMessageAsync_Cards_NonSuccessStatusCode_LogsErrorAndDoesNotThrow()
    {
        var handler = new CapturingHttpMessageHandler(HttpStatusCode.BadRequest);
        var logger = new RecordingLogger<GoogleChatService>();
        var service = CreateService(handler, logger);

        await service.SendMessageAsync(
            WebhookUrl,
            "hello",
            cards: [new GoogleChatCardV2(Title: "Card")],
            cancellationToken: TestContext.Current.CancellationToken);

        var logEntry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Error, logEntry.LogLevel);
        Assert.Contains("Request to Google Chat API failed", logEntry.Message, StringComparison.Ordinal);
        Assert.Contains("BadRequest", logEntry.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task SendMessageAsync_NullOrWhiteSpaceBody_Throws(string? body)
    {
        var service = CreateService(new CapturingHttpMessageHandler(HttpStatusCode.OK));

        await Assert.ThrowsAnyAsync<ArgumentException>(
            () => service.SendMessageAsync(WebhookUrl, body!, cancellationToken: TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task SendMessageAsync_NullOrWhiteSpaceWebhookUrl_Throws(string? webhookUrl)
    {
        var service = CreateService(new CapturingHttpMessageHandler(HttpStatusCode.OK));

        await Assert.ThrowsAnyAsync<ArgumentException>(
            () => service.SendMessageAsync(webhookUrl!, "hello", cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task SendMessageAsync_Cards_NoBodyAndNoCards_ThrowsArgumentException()
    {
        var service = CreateService(new CapturingHttpMessageHandler(HttpStatusCode.OK));

        await Assert.ThrowsAsync<ArgumentException>(
            () => service.SendMessageAsync(
                WebhookUrl,
                bodyMarkdown: null,
                cards: [],
                cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task SendMessageAsync_Cards_EmptyCard_ThrowsArgumentException()
    {
        var service = CreateService(new CapturingHttpMessageHandler(HttpStatusCode.OK));

        await Assert.ThrowsAsync<ArgumentException>(
            () => service.SendMessageAsync(
                WebhookUrl,
                bodyMarkdown: null,
                cards: [new GoogleChatCardV2(Title: null)],
                cancellationToken: TestContext.Current.CancellationToken));

        
    }

    [Fact]
    public async Task SendMessageAsync_RelayConfigured_DoesNotSendRelayCredentialsToGoogle()
    {
        var handler = new CapturingHttpMessageHandler(HttpStatusCode.OK);
        var service = CreateService(handler, options: new GoogleChatServiceOptions
        {
            Relay = new GoogleChatRelayOptions
            {
                BaseAddress = new Uri("https://relay.example.com"),
                CloudflareAccessClientId = "client-id.access",
                CloudflareAccessClientSecret = "secret",
            },
        });

        await service.SendMessageAsync(WebhookUrl, "hello", cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(new Uri(WebhookUrl), handler.RequestUri);
        Assert.Null(handler.Authorization);
        Assert.DoesNotContain("CF-Access-Client-Id", handler.Headers.Keys);
        Assert.DoesNotContain("CF-Access-Client-Secret", handler.Headers.Keys);
    }

    [Fact]
    public async Task SendMessageAsync_RequestsNamedClientFromFactory()
    {
        var handler = new CapturingHttpMessageHandler(HttpStatusCode.OK);
        var factory = new StubHttpClientFactory(handler);
        var service = new GoogleChatService(factory, NullLogger<GoogleChatService>.Instance, Options.Create(new GoogleChatServiceOptions()));

        await service.SendMessageAsync(WebhookUrl, "hello", cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(GoogleChatService.HttpClientName, Assert.Single(factory.RequestedNames));
    }

    [Theory]
    // A list item's wrapped line with extra indentation stays inside the item, so only the newline between
    //   items is protected (Markdig 1.8.0 list-item indent fix).
    [InlineData("- a\n   more\n- b", "- a<br>   more\n- b")]
    // A marker indented 4 columns does not start an ordered list, so its newline is not protected (Markdig 1.7.0, PR #1001).
    [InlineData("para\n    1. b", "para<br>    1. b")]
    // Indented code that starts with a tab is still a code block, so its newlines are protected (Markdig 1.8.0, PR #1012).
    [InlineData("\tcode\n\tline2", "\tcode\n\tline2")]
    // A list right after a link reference definition keeps its boundary newline (Markdig 1.8.0 source-position fixes).
    [InlineData("[a]: https://x\n- one\n- two", "[a]: https://x\n- one\n- two")]
    public async Task SendMessageAsync_Cards_TextParagraph_ReplacesOnlyUnprotectedNewlines(string markdown, string expected)
    {
        var handler = new CapturingHttpMessageHandler(HttpStatusCode.OK);
        var service = CreateService(handler);

        var card = new GoogleChatCardV2(Title: "Report")
        {
            TextParagraphMarkdowns = [markdown],
        };

        await service.SendMessageAsync(
            WebhookUrl,
            bodyMarkdown: null,
            cards: [card],
            cancellationToken: TestContext.Current.CancellationToken);

        var json = await handler.GetRequestJsonAsync();

        var widget = json.GetProperty("cardsV2").EnumerateArray().First()
            .GetProperty("card").GetProperty("sections").EnumerateArray().First()
            .GetProperty("widgets").EnumerateArray().First().GetProperty("textParagraph");

        Assert.Equal(expected, widget.GetProperty("text").GetString());
    }

    private static GoogleChatService CreateService(HttpMessageHandler handler, ILogger<GoogleChatService>? logger = null, GoogleChatServiceOptions? options = null)
        => new(new StubHttpClientFactory(handler), logger ?? NullLogger<GoogleChatService>.Instance, Options.Create(options ?? new GoogleChatServiceOptions()));
}
