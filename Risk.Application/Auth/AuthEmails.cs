using System.Net;

namespace Risk.Application.Auth;

/// <summary>The Danish texts for the auth emails. Inline styles, since mail clients ignore style sheets.</summary>
internal static class AuthEmails
{
    public static (string Subject, string Html, string Text) Confirmation(string userName, string link) => (
        "Bekræft din email til Risk",
        Html(userName,
            "Tak fordi du har oprettet en bruger. Klik på knappen for at bekræfte din email, så kan du logge ind.",
            "Bekræft email", link,
            "Linket virker i 24 timer. Har du ikke oprettet en bruger, kan du se bort fra denne mail."),
        Text(userName,
            "Tak fordi du har oprettet en bruger. Åbn linket for at bekræfte din email, så kan du logge ind:",
            link,
            "Linket virker i 24 timer. Har du ikke oprettet en bruger, kan du se bort fra denne mail."));

    public static (string Subject, string Html, string Text) PasswordReset(string userName, string link) => (
        "Nulstil dit password til Risk",
        Html(userName,
            "Vi har fået en anmodning om at nulstille dit password. Klik på knappen for at vælge et nyt.",
            "Vælg nyt password", link,
            "Linket virker i 1 time og kun én gang. Har du ikke bedt om det, kan du se bort fra denne mail. Dit password er ikke ændret."),
        Text(userName,
            "Vi har fået en anmodning om at nulstille dit password. Åbn linket for at vælge et nyt:",
            link,
            "Linket virker i 1 time og kun én gang. Har du ikke bedt om det, kan du se bort fra denne mail. Dit password er ikke ændret."));

    private static string Text(string userName, string intro, string link, string footer) =>
        $"Hej {userName}\n\n{intro}\n\n{link}\n\n{footer}\n\nRisk";

    private static string Html(string userName, string intro, string button, string link, string footer)
    {
        var name = WebUtility.HtmlEncode(userName);
        var href = WebUtility.HtmlEncode(link);
        return $"""
            <!doctype html>
            <html lang="da">
            <body style="margin:0;background:#0c0a09;font-family:Arial,Helvetica,sans-serif;color:#e7e5e4">
              <table role="presentation" width="100%" cellpadding="0" cellspacing="0" style="background:#0c0a09;padding:32px 16px">
                <tr><td align="center">
                  <table role="presentation" width="100%" cellpadding="0" cellspacing="0" style="max-width:480px;background:#1c1917;border:1px solid #44403c;border-radius:16px;padding:32px">
                    <tr><td style="font-family:Georgia,serif;font-size:32px;font-weight:bold;letter-spacing:6px;color:#fffbeb;text-align:center">RISK</td></tr>
                    <tr><td style="padding-top:24px;font-size:16px;line-height:24px">Hej {name}</td></tr>
                    <tr><td style="padding-top:12px;font-size:16px;line-height:24px">{intro}</td></tr>
                    <tr><td align="center" style="padding:28px 0">
                      <a href="{href}" style="display:inline-block;background:#f59e0b;color:#0c0a09;font-family:Georgia,serif;font-size:18px;font-weight:bold;text-decoration:none;padding:12px 24px;border-radius:12px">{button}</a>
                    </td></tr>
                    <tr><td style="font-size:13px;line-height:20px;color:#a8a29e">Virker knappen ikke, så kopiér dette link ind i browseren:<br><a href="{href}" style="color:#fcd34d;word-break:break-all">{href}</a></td></tr>
                    <tr><td style="padding-top:20px;font-size:13px;line-height:20px;color:#a8a29e">{footer}</td></tr>
                  </table>
                </td></tr>
              </table>
            </body>
            </html>
            """;
    }
}
