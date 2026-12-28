using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Amberline.Beta2009;

/// <summary>
/// The pages a player opens in a browser, on the same encrypted port as the game: sign up, change a password, delete an account, and
/// get the launcher. They follow the sign-up page of another Amberline server. One request per connection, a few fixed addresses, no script, no session.
/// </summary>
internal sealed class WebSite(AccountDesk desk, PlayerPack pack)
{
    private const int MaxHead = 8 * 1024, MaxBody = 4 * 1024;
    public const string SignUpPath = "/register", AccountPath = "/account", StylePath = "/style.css";
    private static readonly TimeSpan SlowestWrite = TimeSpan.FromSeconds(30);
    private static readonly string Style = ReadStyle();

    private sealed record Request(string Method, string Path, Dictionary<string, string> Headers, Dictionary<string, string> Form);
    private sealed record Page(int Status, string Html, string? To = null, string Type = "text/html; charset=utf-8");

    private TcpListener? _behindProxy;

    /// <summary>
    /// The same pages in clear on this computer only, for a web server such as Caddy that gives them an address and a certificate of their own.
    /// It must tell who asks in X-Forwarded-For, for the limits.
    /// </summary>
    public void StartBehindProxy(IPEndPoint address)
    {
        _behindProxy = new TcpListener(address);
        _behindProxy.Start(100);
        _ = Accept(_behindProxy);
        Log.Write("server", $"pages for a web server at http://{address}{SignUpPath}");
    }

    public void Stop() => _behindProxy?.Stop();

    private async Task Accept(TcpListener listener)
    {
        while (true)
        {
            TcpClient client;
            try { client = await listener.AcceptTcpClientAsync(); }
            catch (Exception error) when (error is ObjectDisposedException or InvalidOperationException or SocketException) { return; }
            _ = Task.Run(async () =>
            {
                using var _ = client;
                using var greeting = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                try { await Serve(client.GetStream(), [], null, greeting.Token); }
                catch (Exception error) when (error is IOException or SocketException or ObjectDisposedException or OperationCanceledException) { }
                catch (Exception error) { Log.Write("server", $"page FAILED: {error.GetType().Name} {error.Message}"); }
            });
        }
    }

    /// <summary>Answers one request. The first bytes of the connection were read already.</summary>
    public async Task Serve(Stream stream, byte[] first, string? origin, CancellationToken greeting)
    {
        Page page;
        var head = false;
        try
        {
            if (await Read(stream, first, greeting) is not { } request) return;
            head = request.Method == "HEAD";
            // Only the web server of this computer has no origin of its own; the last address of the header is the one it saw itself.
            var from = origin ?? (IPAddress.TryParse(request.Headers.GetValueOrDefault("X-Forwarded-For")?.Split(',')[^1].Trim(), out var seen) ? Gateway.AddressText(new(seen, 0)) : "web");
            if (request.Path == PlayerPack.WebPath && request.Method is ("GET" or "HEAD") && pack.Path is { } file) { await SendFile(stream, file, from, head); return; }
            page = await Task.Run(() => Answer(request, from), CancellationToken.None);
        }
        catch (InvalidDataException) { page = Message(400, "Request not understood", "Start again from the sign-up page."); }
        await Send(stream, page, head);
    }

    /// <summary>For a browser that did not use encryption: where to go instead.</summary>
    public static byte[] ToEncrypted(string address, int port) =>
        Encoding.ASCII.GetBytes($"HTTP/1.1 301 Moved Permanently\r\nLocation: https://{address}:{port}{SignUpPath}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");

    // Requests

    private static async Task<Request?> Read(Stream stream, byte[] first, CancellationToken stop)
    {
        var buffer = new byte[MaxHead];
        first.CopyTo(buffer, 0);
        int length = first.Length, end;
        while ((end = buffer.AsSpan(0, length).IndexOf("\r\n\r\n"u8)) < 0)
        {
            if (length == buffer.Length) throw new InvalidDataException("request too long");
            var read = await stream.ReadAsync(buffer.AsMemory(length), stop);
            if (read == 0) return null;
            length += read;
        }
        var lines = Encoding.Latin1.GetString(buffer, 0, end).Split("\r\n");
        if (lines[0].Split(' ') is not [var method, ['/', ..] target, "HTTP/1.1" or "HTTP/1.0"]) throw new InvalidDataException("not a request");
        Dictionary<string, string> headers = new(StringComparer.OrdinalIgnoreCase), form = [];
        foreach (var line in lines[1..])
            if (line.IndexOf(':') is > 0 and var colon) headers[line[..colon].Trim()] = line[(colon + 1)..].Trim();
        if (method == "POST")
        {
            if (headers.ContainsKey("Transfer-Encoding") || !int.TryParse(headers.GetValueOrDefault("Content-Length"), System.Globalization.NumberStyles.None, null, out var size) || size > MaxBody)
                throw new InvalidDataException("bad length");
            var body = new byte[size];
            var have = Math.Min(size, length - end - 4);
            buffer.AsSpan(end + 4, have).CopyTo(body);
            await stream.ReadExactlyAsync(body.AsMemory(have), stop);
            foreach (var pair in Encoding.ASCII.GetString(body).Split('&'))
                if (pair.Split('=', 2) is [var name, var value]) form.TryAdd(WebUtility.UrlDecode(name), WebUtility.UrlDecode(value));
        }
        return new(method, target.Split('?')[0], headers, form);
    }

    private Page Answer(Request request, string from)
    {
        // Another site cannot use the browser of its visitors to send these forms.
        if (request.Method == "POST" && request.Headers.GetValueOrDefault("Sec-Fetch-Site") is "cross-site") return Message(403, "Refused", "Open the sign-up page directly.");
        return (request.Method, request.Path) switch
        {
            ("GET" or "HEAD", "/") => new(302, "", desk.Door.SignUps ? SignUpPath : AccountPath),
            ("GET" or "HEAD", StylePath) => new(200, Style, Type: "text/css; charset=utf-8"),
            ("GET" or "HEAD", SignUpPath) => desk.Door.SignUps ? SignUpForm(200, [], "", "", "") : Closed(),
            ("POST", SignUpPath) => SignUp(request.Form, from),
            ("GET" or "HEAD", AccountPath) => AccountForms(200, null, "", []),
            ("POST", AccountPath) => Change(request.Form, from),
            (_, SignUpPath or AccountPath or "/" or StylePath or PlayerPack.WebPath) when request.Method is not ("GET" or "HEAD") => Message(405, "Refused", "This page does not take that request."),
            _ => Message(404, "Page not found", "There is nothing at this address."),
        };
    }

    private Page SignUp(Dictionary<string, string> form, string from)
    {
        if (!desk.Door.SignUps) return Closed();
        var (login, name) = (Field(form, "username").Trim().ToLowerInvariant(), Field(form, "summoner").Trim());
        var code = Field(form, "code");
        var problems = desk.Register(login, name, Field(form, "password"), code, from);
        if (problems is [(null, AccountDesk.TooMany)]) return Message(429, "Too many sign-ups", "Try again in an hour.");
        return problems.Count > 0 ? SignUpForm(400, problems, login, name, code) : Shown(200, $"""
            <h1>Your account is ready</h1>
            <p class=notice role=status>Log in from the game's menu with the username <b>{Safe(login)}</b> and your password.</p>
            <p>Other players see you as <b>{Safe(name.Length > 0 ? name : login)}</b>.</p>
            {Download()}
            <p class=already><a href={AccountPath}>Change your password or delete the account</a></p>
            """);
    }

    private Page Change(Dictionary<string, string> form, string from)
    {
        var (login, password) = (Field(form, "username").Trim(), Field(form, "password"));
        if (!desk.MayChange(from)) return Message(429, "Too many attempts", "Try again in an hour.");
        if (Field(form, "action") == "delete")
        {
            if (Field(form, "confirm") != "yes") return AccountForms(400, "delete", login, [("del-confirm", "Tick the box to confirm the deletion.")]);
            return desk.Delete(login, password, from) is { } kept ? AccountForms(400, "delete", login, [(kept == Lobby.WrongPassword ? "del-username" : null, kept)])
                : Message(200, "Account deleted", "Your account is deleted, along with its masteries, runes and friends list.", good: true);
        }
        var wanted = Field(form, "new");
        if (AccountStore.CheckPassword(wanted, login) is { } rule) return AccountForms(400, "password", login, [("pw-new", rule)]);
        if (wanted != Field(form, "again")) return AccountForms(400, "password", login, [("pw-again", "Type the same new password twice.")]);
        return desk.ChangePassword(login, password, wanted, from) is { } refusal ? AccountForms(400, "password", login, [(refusal == Lobby.WrongPassword ? "pw-username" : null, refusal)])
            : Message(200, "Password changed", "Your password is changed. Log in to the game again.", good: true);
    }

    private static string Field(Dictionary<string, string> form, string name) => form.GetValueOrDefault(name) ?? "";

    // Pages

    private Page SignUpForm(int status, List<(string? Field, string Text)> problems, string login, string name, string code)
    {
        string? At(string id) => problems.FirstOrDefault(p => p.Field == id).Text;
        return Shown(status, $"""
            <h1>Create an account</h1>
            {Errors(problems)}
            <form method=post action={SignUpPath} novalidate>
            {Input("username", "Username", "To log in: 3 to 24 letters without accents, digits or _.", At("username"), $"required maxlength=24 autocomplete=username autocapitalize=none spellcheck=false value=\"{Safe(login)}\"")}
            {Input("summoner", "Summoner name", "What other players see, 16 characters at most. If left empty, your username is used.", At("summoner"), $"maxlength=16 autocomplete=off spellcheck=false value=\"{Safe(name)}\"", required: false)}
            {Input("password", "Password", "At least 10 characters.", At("password"), "type=password required minlength=10 maxlength=128 autocomplete=new-password")}
            {(desk.Door.InvitationCode.Length == 0 ? "" : Input("code", "Invitation code", "Given by the person who runs the server.", At("code"), $"required maxlength=100 autocomplete=off value=\"{Safe(code)}\""))}
            <div class=actions><button type=submit>Create account</button></div></form>
            <p class=already>Already have an account? <a href={AccountPath}>Change your password or delete the account</a></p>
            {Download()}
            """);
    }

    private static Page AccountForms(int status, string? sent, string login, List<(string? Field, string Text)> problems)
    {
        string? At(string id) => problems.FirstOrDefault(p => p.Field == id).Text;
        string Name(string form) => sent == form ? Safe(login) : "";
        return Shown(status, $"""
            <h1>My account</h1>
            {Errors(problems)}
            <h2>New password</h2>
            <form method=post action={AccountPath} novalidate><input type=hidden name=action value=password>
            {Input("pw-username", "Username", null, At("pw-username"), $"required maxlength=24 autocomplete=username value=\"{Name("password")}\"", name: "username")}
            {Input("pw-password", "Current password", null, At("pw-password"), "type=password required maxlength=128 autocomplete=current-password", name: "password")}
            {Input("pw-new", "New password", "At least 10 characters.", At("pw-new"), "type=password required minlength=10 maxlength=128 autocomplete=new-password", name: "new")}
            {Input("pw-again", "New password again", null, At("pw-again"), "type=password required minlength=10 maxlength=128 autocomplete=new-password", name: "again")}
            <div class=actions><button type=submit>Change password</button></div></form>
            <p>Forgotten your username or password? The person who runs the server can give you a new password.</p>
            <h2>Delete my account</h2>
            <p>The account is deleted for good.</p>
            <form method=post action={AccountPath} novalidate><input type=hidden name=action value=delete>
            {Input("del-username", "Username", null, At("del-username"), $"required maxlength=24 autocomplete=username value=\"{Name("delete")}\"", name: "username")}
            {Input("del-password", "Password", null, null, "type=password required maxlength=128 autocomplete=current-password", name: "password")}
            <label class=choice><input type=checkbox id=del-confirm name=confirm value=yes required>I understand that my account will be deleted and that this cannot be undone</label>
            <div class=actions><button type=submit>Delete my account</button></div></form>
            """);
    }

    private Page Closed() => Shown(403, $"<h1>Sign-ups closed</h1><p>This server is not taking new accounts at the moment.</p>{Download()}<p class=already><a href={AccountPath}>My account</a></p>");

    private string Download() => pack.Path is null ? "" : $"<h2>To play</h2><p><a href={PlayerPack.WebPath}>Download the launcher</a> ({pack.Megabytes} MB). You also need your own copy of the 0.9.22.14 beta: the launcher asks where it is.</p>";

    private static Page Message(int status, string title, string text, bool good = false) =>
        Shown(status, $"<h1>{title}</h1><p{(good ? " class=notice role=status" : "")}>{text}</p><p class=already><a href={SignUpPath}>Create an account</a> · <a href={AccountPath}>My account</a></p>");

    private static Page Shown(int status, string content)
    {
        var title = content[(content.IndexOf("<h1>", StringComparison.Ordinal) + 4)..content.IndexOf("</h1>", StringComparison.Ordinal)];
        return new(status, $"""
            <!doctype html><html lang=en><head><meta charset=utf-8><meta name=viewport content="width=device-width, initial-scale=1"><meta name=robots content="noindex, nofollow">
            <title>{title} · Beta 2009</title><link rel=stylesheet href={StylePath}></head>
            <body><a class=skip href=#main>Skip to content</a><header><p class=wordmark>Beta 2009</p></header>
            <main id=main tabindex=-1>{content}</main></body></html>
            """);
    }

    private static string Errors(List<(string? Field, string Text)> problems) => problems.Count == 0 ? "" :
        $"<div class=error-summary role=alert tabindex=-1 autofocus><h2>To correct</h2><ul>{string.Concat(problems.Select(p => p.Field is null ? $"<li>{Safe(p.Text)}</li>" : $"<li><a href=#{p.Field}>{Safe(p.Text)}</a></li>"))}</ul></div>";

    private static string Input(string id, string label, string? hint, string? problem, string attributes, bool required = true, string? name = null)
    {
        var described = string.Join(' ', new[] { hint is null ? null : id + "-hint", problem is null ? null : id + "-error" }.OfType<string>());
        return $"<label for={id}>{label}{(required ? "" : " <span class=req>(optional)</span>")}</label>{(hint is null ? "" : $"<p class=hint id={id}-hint>{hint}</p>")}"
            + (problem is null ? "" : $"<p class=field-error id={id}-error>{Safe(problem)}</p>")
            + $"<input id={id} name={name ?? id} {attributes}{(described.Length > 0 ? $" aria-describedby=\"{described}\"" : "")}{(problem is null ? "" : " aria-invalid=true")}>";
    }

    private static string Safe(string text) => WebUtility.HtmlEncode(text);

    private static string ReadStyle()
    {
        using var reader = new StreamReader(typeof(WebSite).Assembly.GetManifestResourceStream("page.css")!);
        return reader.ReadToEnd();
    }

    // Answers

    private static async Task Send(Stream stream, Page page, bool headOnly)
    {
        var body = Encoding.UTF8.GetBytes(page.Html);
        await Write(stream, Head(page.Status, page.Type, body.Length, page.To is { } to ? $"Location: {to}\r\n" : ""));
        if (!headOnly) await Write(stream, body);
    }

    private static byte[] Head(int status, string type, long length, string more) => Encoding.ASCII.GetBytes(
        $"HTTP/1.1 {status} {(HttpStatusCode)status}\r\nContent-Type: {type}\r\nContent-Length: {length}\r\n{more}Connection: close\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\nReferrer-Policy: no-referrer\r\nX-Robots-Tag: noindex, nofollow\r\n"
        + "Content-Security-Policy: default-src 'none'; style-src 'self'; form-action 'self'; frame-ancestors 'none'; base-uri 'none'\r\n\r\n");

    private async Task SendFile(Stream stream, string path, string from, bool headOnly)
    {
        using var turn = headOnly ? null : pack.Take(from);
        if (!headOnly && turn is null) { await Send(stream, Message(429, "Too many downloads", "Try again in a few minutes."), false); return; }
        await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        await Write(stream, Head(200, "application/zip", file.Length, $"Content-Disposition: attachment; filename=\"{PlayerPack.FileName}\"\r\n"));
        if (headOnly) return;
        var buffer = new byte[64 * 1024];
        int read;
        while ((read = await file.ReadAsync(buffer)) > 0) await Write(stream, buffer.AsMemory(0, read));
    }

    private static async Task Write(Stream stream, ReadOnlyMemory<byte> data)
    {
        using var stop = new CancellationTokenSource(SlowestWrite);
        await stream.WriteAsync(data, stop.Token);
    }
}
