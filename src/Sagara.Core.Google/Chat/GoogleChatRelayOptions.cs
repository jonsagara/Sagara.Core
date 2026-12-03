namespace Sagara.Core.Google.Chat;

/// <summary>
/// Connection settings for the Google Chat throttling relay: a service that queues messages per Google Chat
/// space and forwards them to Google no faster than Google Workspace's limit of one message per second per space.
/// The relay sits behind Cloudflare Access, and requests authenticate with an Access service token.
/// </summary>
/// <remarks>
/// All properties are required when the relay is configured. They are validated when the options are first
/// resolved (at host startup, for hosted apps), not here, so that they can be bound from configuration.
/// </remarks>
public sealed class GoogleChatRelayOptions
{
    /// <summary>
    /// The relay's base address, e.g. <c>https://chatrelay.example.com</c>. Must be an absolute <c>https</c> URI.
    /// </summary>
    public Uri? BaseAddress { get; set; }

    /// <summary>
    /// The Client ID of the Cloudflare Access service token, sent to the relay in the <c>CF-Access-Client-Id</c>
    /// header.
    /// </summary>
    public string? CloudflareAccessClientId { get; set; }

    /// <summary>
    /// The Client Secret of the Cloudflare Access service token, sent to the relay in the
    /// <c>CF-Access-Client-Secret</c> header. Treat this as a secret: keep it in user-secrets, environment
    /// variables, or a secret store rather than in <c>appsettings.json</c>.
    /// </summary>
    public string? CloudflareAccessClientSecret { get; set; }
}
