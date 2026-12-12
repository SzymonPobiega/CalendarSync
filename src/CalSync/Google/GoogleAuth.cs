using System.Net;
using Google.Apis.Auth.OAuth2;
using Google.Apis.Auth.OAuth2.Requests;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace CalSync.Google;

/// <summary>One-off interactive OAuth flow that prints a refresh token for the configuration. Run it on a machine with a browser.</summary>
public static class GoogleAuth
{
    private const int Port = 8765;

    public static async Task<int> RunAsync(IServiceProvider sp, string? account, CancellationToken ct)
    {
        var options = sp.GetRequiredService<IOptions<CalSyncOptions>>().Value;
        if (account is null || !options.Google.TryGetValue(account, out var acc) || string.IsNullOrWhiteSpace(acc.ClientId))
        {
            Console.Error.WriteLine($"Usage: CalSync auth <account>   (configured with ClientId/ClientSecret under CalSync:Google: {string.Join(", ", options.Google.Keys)})");
            return 2;
        }

        var redirect = $"http://127.0.0.1:{Port}/";
        var url = new GoogleAuthorizationCodeRequestUrl(new Uri(GoogleAuthConsts.AuthorizationUrl))
        {
            ClientId = acc.ClientId,
            RedirectUri = redirect,
            Scope = string.Join(' ', GoogleCalendars.Scopes),
            ResponseType = "code",
            AccessType = "offline",   // we need a refresh token
            Prompt = "consent",       // ... even if this client was authorised before
        }.Build();

        using var listener = new HttpListener();
        listener.Prefixes.Add(redirect);
        listener.Start();
        Console.WriteLine($"Open this URL in a browser and sign in with the '{account}' Google account:\n\n{url}\n");

        var context = await listener.GetContextAsync().WaitAsync(TimeSpan.FromMinutes(5), ct);
        var code = context.Request.QueryString["code"];
        var error = context.Request.QueryString["error"];
        var page = System.Text.Encoding.UTF8.GetBytes(code is null ? $"Failed: {error}" : "Done - you can close this tab and return to the terminal.");
        await context.Response.OutputStream.WriteAsync(page, ct);
        context.Response.Close();
        if (code is null) { Console.Error.WriteLine($"Authorisation failed: {error}"); return 1; }

        var token = await GoogleCalendars.CreateFlow(acc).ExchangeCodeForTokenAsync(account, code, redirect, ct);
        if (string.IsNullOrEmpty(token.RefreshToken)) { Console.Error.WriteLine("Google returned no refresh token."); return 1; }

        Console.WriteLine($"Refresh token for '{account}' (put it at CalSync:Google:{account}:RefreshToken):\n\n{token.RefreshToken}\n");
        return 0;
    }
}
