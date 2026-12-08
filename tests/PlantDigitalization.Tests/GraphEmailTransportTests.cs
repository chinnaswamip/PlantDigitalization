using System.Net;
using Microsoft.Extensions.Options;
using MimeKit;
using PlantDigitalization.Platform.Email;

namespace PlantDigitalization.Tests;

/// <summary>Sending through Microsoft Graph: app token by client credentials, then sendMail as the sender mailbox.</summary>
public sealed class GraphEmailTransportTests
{
    private sealed class FakeMicrosoft : HttpMessageHandler
    {
        public List<(HttpRequestMessage Request, string Body)> Calls { get; } = new();
        public HttpStatusCode SendStatus { get; set; } = HttpStatusCode.Accepted;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls.Add((request, request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct)));
            if (request.RequestUri!.Host == "login.microsoftonline.com")
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"access_token\":\"tok-123\",\"expires_in\":3599,\"token_type\":\"Bearer\"}") };
            return new HttpResponseMessage(SendStatus) { Content = new StringContent(SendStatus == HttpStatusCode.Accepted ? "" : "{\"error\":{\"code\":\"ErrorAccessDenied\",\"message\":\"Access to OData is disabled.\"}}") };
        }
    }

    private sealed class Factory(HttpMessageHandler h) : IHttpClientFactory { public HttpClient CreateClient(string name) => new(h, disposeHandler: false); }

    private static (EmailTransport, FakeMicrosoft) Make(string tenant)
    {
        var fake = new FakeMicrosoft();
        var o = Options.Create(new EmailOptions
        {
            Mode = EmailMode.Graph, FromAddress = "contact@example.test",
            OAuth = new EmailOptions.OAuthSettings { TenantId = tenant, ClientId = "client-1", ClientSecret = "secret-1" },
        });
        return (new EmailTransport(o, new Factory(fake), TimeProvider.System), fake);
    }

    private static MimeMessage Msg()
    {
        var m = new MimeMessage();
        m.From.Add(MailboxAddress.Parse("contact@example.test")); m.To.Add(MailboxAddress.Parse("someone@example.test"));
        m.Subject = "Hello"; m.Body = new TextPart("plain") { Text = "Body" };
        return m;
    }

    [Fact]
    public async Task Gets_an_app_token_once_and_sends_the_mime_message_as_the_sender_mailbox()
    {
        var (t, fake) = Make("tenant-" + Guid.NewGuid().ToString("N")[..6]);
        await t.SendAsync(Msg(), CancellationToken.None);
        await t.SendAsync(Msg(), CancellationToken.None);

        var tokenCalls = fake.Calls.Where(c => c.Request.RequestUri!.Host == "login.microsoftonline.com").ToList();
        Assert.Single(tokenCalls); // cached
        Assert.Contains("grant_type=client_credentials", tokenCalls[0].Body);
        Assert.Contains("scope=https%3A%2F%2Fgraph.microsoft.com%2F.default", tokenCalls[0].Body);

        var sends = fake.Calls.Where(c => c.Request.RequestUri!.Host == "graph.microsoft.com").ToList();
        Assert.Equal(2, sends.Count);
        Assert.Equal("/v1.0/users/contact%40example.test/sendMail", sends[0].Request.RequestUri!.AbsolutePath);
        Assert.Equal("Bearer", sends[0].Request.Headers.Authorization!.Scheme);
        Assert.Equal("tok-123", sends[0].Request.Headers.Authorization!.Parameter);
        Assert.Contains("Subject: Hello", System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(sends[0].Body)));
    }

    [Fact]
    public async Task A_refusal_is_reported_with_microsofts_error_code_and_without_the_token()
    {
        var (t, fake) = Make("tenant-" + Guid.NewGuid().ToString("N")[..6]);
        fake.SendStatus = HttpStatusCode.Forbidden;
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => t.SendAsync(Msg(), CancellationToken.None));
        Assert.Contains("ErrorAccessDenied", ex.Message);
        Assert.DoesNotContain("tok-123", ex.Message);
        Assert.DoesNotContain("secret-1", ex.Message);
    }
}
