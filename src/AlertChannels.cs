namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Net;
    using System.Net.Mail;
    using System.Text;
    using System.Text.RegularExpressions;
    using System.Threading;

    // 1.6 (A): where alerts go. A Teams Workflows webhook and an SMTP server. Every text in a message is data: it is
    // cleaned here, so that nothing a PC wrote becomes a link or a mention. The webhook address is a secret and never
    // appears in a message, an error text or a log.

    public sealed class AlertMessage
    {
        public string Title = "";
        public readonly List<string> Lines = new List<string>();
        // Short facts under the lines, such as the store and the time. Name, value.
        public readonly List<KeyValuePair<string, string>> Facts = new List<KeyValuePair<string, string>>();

        public void Fact(string name, string value)
        {
            Facts.Add(new KeyValuePair<string, string>(name, value));
        }
    }

    // Something could not be sent, with a plain sentence in Message.
    public sealed class AlertSendException : Exception
    {
        public AlertSendException(string message) : base(message) { }
    }

    public interface IAlertChannel
    {
        // "teams" or "mail", as the state file names it.
        string Key { get; }
        string Name { get; }
        void Send(AlertMessage message);
    }

    public static class AlertText
    {
        public const int MaxLine = 300;

        // One line without control characters or marks that change the reading direction, cut to max.
        public static string Plain(string s, int max)
        {
            if (string.IsNullOrEmpty(s)) return "";
            StringBuilder b = new StringBuilder();
            bool space = false;
            foreach (char c in s)
            {
                bool gap = c <= ' ' || c == '\u007F' || (c >= '\u0080' && c <= '\u009F') || HoldFeed.IsHiddenMark(c) || c == '\u00A0';
                if (gap) { space = b.Length > 0; continue; }
                if (space) b.Append(' ');
                space = false;
                b.Append(c);
            }
            string t = b.ToString();
            if (t.Length <= max) return t;
            int cut = Math.Max(0, max - 3);
            // Never half of a surrogate pair.
            if (cut > 0 && char.IsHighSurrogate(t[cut - 1])) cut--;
            return t.Substring(0, cut).TrimEnd() + "...";
        }

        // Addresses must not turn into links.
        public static string NoLinks(string s)
        {
            string t = Regex.Replace(s ?? "", "://+", ": ");
            return Regex.Replace(t, @"(?i)\bwww\.", "www ");
        }

        // For an Adaptive Card: the characters of its markdown and of a Teams mention are swapped for look-alikes,
        // because a backslash escape is not honoured by every Teams client.
        public static string Card(string s, int max)
        {
            string t = NoLinks(Plain(s, max));
            StringBuilder b = new StringBuilder(t.Length);
            foreach (char c in t)
            {
                switch (c)
                {
                    case '[': b.Append('('); break;
                    case ']': b.Append(')'); break;
                    case '<': b.Append('\u2039'); break;
                    case '>': b.Append('\u203A'); break;
                    case '*': b.Append('\u2217'); break;
                    case '_': b.Append('\uFF3F'); break;
                    case '~': b.Append('\u223C'); break;
                    case '`': b.Append('\''); break;
                    case '#': b.Append('\uFF03'); break;
                    case '@': b.Append('\uFF20'); break;
                    default: b.Append(c); break;
                }
            }
            // {{DATE()}} and {{TIME()}} are functions of Adaptive Cards.
            string r = b.ToString();
            while (r.Contains("{{")) r = r.Replace("{{", "{ {"); // 1.6 review: three in a row left two
            return r;
        }
    }

    // The rules for the address of a webhook.
    public static class AlertWebhook
    {
        public const int MaxLength = 4000;
        static readonly Regex RxLabel = new Regex(@"^[A-Za-z0-9]([A-Za-z0-9-]{0,61}[A-Za-z0-9])?\z", RegexOptions.CultureInvariant);

        // Null when the address can be used, else why not. The sentence never repeats the address.
        public static string Check(string url)
        {
            const string form = "Paste the whole address that Teams gives for the workflow. It starts with https://.";
            if (string.IsNullOrEmpty(url)) return form;
            if (url.Length > MaxLength) return "The address is too long.";
            foreach (char c in url)
                if (c <= ' ' || c == '\\' || c >= '\u007F') return "The address holds a space or a character it cannot have. " + form;
            Uri u;
            if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || !Uri.TryCreate(url, UriKind.Absolute, out u) || u.Scheme != Uri.UriSchemeHttps) return form;
            if (!u.IsDefaultPort) return "The address must use the normal https port.";
            if (!string.IsNullOrEmpty(u.UserInfo)) return "The address must not hold a user name.";
            if (!IsDnsName(HostText(url)) || !IsDnsName(u.Host)) return "The address must name a server by its DNS name, not by a number and not this PC.";
            return null;
        }

        // The host as it is written, before .NET turns 2130706433 or 127.1 into something else.
        static string HostText(string url)
        {
            string s = url.Substring("https://".Length);
            int end = s.IndexOfAny(new char[] { '/', '?', '#' });
            if (end >= 0) s = s.Substring(0, end);
            s = s.Substring(s.LastIndexOf('@') + 1);
            int colon = s.LastIndexOf(':');
            return colon >= 0 && s.IndexOf(']') < colon ? s.Substring(0, colon) : s;
        }

        static bool IsDnsName(string host)
        {
            if (string.IsNullOrEmpty(host) || host.Length > 253) return false;
            string[] labels = host.Split('.');
            if (labels.Length < 2) return false;
            foreach (string l in labels) if (!RxLabel.IsMatch(l)) return false;
            string last = labels[labels.Length - 1].ToLowerInvariant();
            // A last part that starts with a digit is a number written some other way.
            return last[0] >= 'a' && last[0] <= 'z' && last != "localhost";
        }

        // The host alone, for the page. Empty when the address cannot be used.
        public static string Host(string url)
        {
            return Check(url) == null ? new Uri(url).Host.ToLowerInvariant() : "";
        }
    }

    // The wire to a webhook. Tests replace it.
    public interface IAlertHttp
    {
        // The status code, or 0 when the server was not reached.
        int Post(string url, byte[] body);
    }

    // No redirect is followed and the body of the answer is not read: only the status counts.
    public sealed class HttpAlertHttp : IAlertHttp
    {
        const int TimeoutMs = 20000;

        public int Post(string url, byte[] body)
        {
            HttpWebRequest req = GraphHttp.Create(url, TimeoutMs);
            req.Method = "POST";
            req.ContentType = "application/json; charset=utf-8";
            req.ContentLength = body.Length;
            req.KeepAlive = false;
            HttpWebResponse resp = null;
            using (Timer stopper = new Timer(delegate { try { req.Abort(); } catch (Exception) { } }, null, TimeoutMs, Timeout.Infinite))
            {
                try
                {
                    using (Stream s = req.GetRequestStream()) s.Write(body, 0, body.Length);
                    try { resp = (HttpWebResponse)req.GetResponse(); }
                    catch (WebException ex)
                    {
                        resp = ex.Response as HttpWebResponse;
                        if (resp == null) return 0;
                    }
                    return (int)resp.StatusCode;
                }
                catch (WebException) { return 0; }
                catch (IOException) { return 0; }
                catch (ObjectDisposedException) { return 0; }
                finally
                {
                    // Abort first: closing a response whose body was not read would otherwise wait for the rest of it.
                    try { req.Abort(); } catch (Exception) { }
                    try { if (resp != null) resp.Close(); } catch (Exception) { }
                }
            }
        }
    }

    public sealed class TeamsChannel : IAlertChannel
    {
        readonly string url;
        readonly IAlertHttp http;

        public TeamsChannel(string url, IAlertHttp http)
        {
            this.url = url;
            this.http = http ?? new HttpAlertHttp();
        }

        public string Key { get { return "teams"; } }
        public string Name { get { return "Teams"; } }

        public void Send(AlertMessage message)
        {
            if (AlertWebhook.Check(url) != null) throw new AlertSendException("The saved webhook address cannot be used. Enter it again.");
            int status;
            // What .NET says about a failed call can hold the address, so its words are not passed on.
            try { status = http.Post(url, new UTF8Encoding(false).GetBytes(Json(message))); }
            catch (Exception) { throw new AlertSendException("The message could not be sent to " + AlertWebhook.Host(url) + "."); }
            if (status >= 200 && status < 300) return;
            if (status == 0) throw new AlertSendException(AlertWebhook.Host(url) + " was not reached.");
            string answered = AlertWebhook.Host(url) + " answered " + status.ToString(CultureInfo.InvariantCulture);
            if (status >= 300 && status < 400) throw new AlertSendException(answered + ", which sends the message on to another address. That is not followed.");
            throw new AlertSendException(answered + ". Check that the workflow is on and that the address is the current one.");
        }

        // The body a Teams workflow takes: one Adaptive Card 1.4 with TextBlocks and a FactSet.
        public static string Json(AlertMessage m)
        {
            JsonWriter w = new JsonWriter(true);
            w.Begin(null).Str("type", "message").BeginArray("attachments").Begin(null);
            w.Str("contentType", "application/vnd.microsoft.card.adaptive").Str("contentUrl", null);
            w.Begin("content").Str("$schema", "http://adaptivecards.io/schemas/adaptive-card.json").Str("type", "AdaptiveCard").Str("version", "1.4");
            w.BeginArray("body");
            w.Begin(null).Str("type", "TextBlock").Str("text", AlertText.Card(m.Title, 100)).Str("weight", "Bolder").Str("size", "Medium").Bool("wrap", true).End();
            foreach (string line in m.Lines)
                w.Begin(null).Str("type", "TextBlock").Str("text", AlertText.Card(line, AlertText.MaxLine)).Bool("wrap", true).End();
            if (m.Facts.Count > 0)
            {
                w.Begin(null).Str("type", "FactSet").BeginArray("facts");
                foreach (KeyValuePair<string, string> f in m.Facts)
                    w.Begin(null).Str("title", AlertText.Card(f.Key, 40)).Str("value", AlertText.Card(f.Value, AlertText.MaxLine)).End();
                w.End().End();
            }
            w.End().End().End().End().End();
            return w.ToString();
        }
    }

    // How to reach the mail server. There is no sign-in: it is meant for an internal relay.
    public sealed class AlertMailSettings
    {
        public const int MaxRecipients = 10;

        public string Host = "";
        public int Port = 25;
        public bool Tls;
        public string From = "";
        // One or more addresses, separated by ; or ,
        public string To = "";

        static readonly Regex RxHost = new Regex(@"^[A-Za-z0-9]([A-Za-z0-9.-]{0,251}[A-Za-z0-9])?\z", RegexOptions.CultureInvariant);
        static readonly Regex RxAddress = new Regex(@"^[A-Za-z0-9._%+'-]{1,64}@[A-Za-z0-9-]{1,63}(\.[A-Za-z0-9-]{1,63})+\z", RegexOptions.CultureInvariant);

        public static bool IsAddress(string s)
        {
            return s != null && s.Length <= 254 && RxAddress.IsMatch(s);
        }

        public static List<string> Recipients(string to)
        {
            List<string> l = new List<string>();
            foreach (string part in (to ?? "").Split(';', ','))
                if (part.Trim(' ').Length > 0) l.Add(part.Trim(' '));
            return l;
        }

        // Null when a message can be sent with these values, else why not.
        public string Problem()
        {
            if (!RxHost.IsMatch(Host ?? "")) return "Enter the name of the mail server, such as smtp.contoso.example.";
            if (Port < 1 || Port > 65535) return "The port of the mail server is a number from 1 to 65535. It is usually 25.";
            if (!IsAddress(From)) return "Enter the sender as one address, such as patchvice@contoso.example.";
            List<string> to = Recipients(To);
            if (to.Count == 0) return "Enter at least one address to send to.";
            if (to.Count > MaxRecipients) return "Enter at most " + MaxRecipients.ToString(CultureInfo.InvariantCulture) + " addresses, or use a distribution list.";
            foreach (string a in to)
                if (!IsAddress(a)) return "One of the addresses to send to is not an address. Separate several with a semicolon.";
            return null;
        }
    }

    // The mail client. Tests replace it.
    public interface IAlertSmtp
    {
        void Send(AlertMailSettings server, MailMessage message);
    }

    // Mono marks SmtpClient as obsolete; .NET Framework 4.5 has nothing else built in and no package is added.
#pragma warning disable 618
    public sealed class NetAlertSmtp : IAlertSmtp
    {
        public void Send(AlertMailSettings server, MailMessage message)
        {
            // 1.6 review: .NET Framework 4.5 does not offer TLS 1.2 by default, and a run that only sends mail sets it nowhere else.
            try { System.Net.ServicePointManager.SecurityProtocol |= (System.Net.SecurityProtocolType)3072; } catch (Exception) { }
            SmtpClient c = new SmtpClient(server.Host, server.Port);
            try
            {
                c.DeliveryMethod = SmtpDeliveryMethod.Network;
                c.EnableSsl = server.Tls;
                c.UseDefaultCredentials = false;
                c.Credentials = null;
                c.Timeout = 20000;
                c.Send(message);
            }
            // 1.6 review: the goodbye to the server comes after the message was taken. When it fails, the message must not count as
            // not sent, or it would be sent again.
            finally { try { c.Dispose(); } catch (Exception) { } }
        }
    }

#pragma warning restore 618

    public sealed class MailChannel : IAlertChannel
    {
        readonly AlertMailSettings server;
        readonly IAlertSmtp smtp;

        public MailChannel(AlertMailSettings server, IAlertSmtp smtp)
        {
            this.server = server;
            this.smtp = smtp ?? new NetAlertSmtp();
        }

        public string Key { get { return "mail"; } }
        public string Name { get { return "E-mail"; } }

        public static string Body(AlertMessage m)
        {
            StringBuilder b = new StringBuilder();
            foreach (string line in m.Lines) b.Append(AlertText.NoLinks(AlertText.Plain(line, AlertText.MaxLine))).Append("\r\n");
            if (m.Facts.Count > 0) b.Append("\r\n");
            foreach (KeyValuePair<string, string> f in m.Facts)
                b.Append(AlertText.Plain(f.Key, 40)).Append(": ").Append(AlertText.NoLinks(AlertText.Plain(f.Value, AlertText.MaxLine))).Append("\r\n");
            return b.ToString();
        }

        public void Send(AlertMessage message)
        {
            string problem = server.Problem();
            if (problem != null) throw new AlertSendException(problem);
            try
            {
                using (MailMessage m = new MailMessage())
                {
                    m.From = new MailAddress(server.From);
                    foreach (string a in AlertMailSettings.Recipients(server.To)) m.To.Add(new MailAddress(a));
                    // One line, so that no text can add a header.
                    m.Subject = AlertText.Plain(message.Title, 100);
                    m.SubjectEncoding = Encoding.UTF8;
                    m.Body = Body(message);
                    m.BodyEncoding = Encoding.UTF8;
                    m.IsBodyHtml = false;
                    smtp.Send(server, m);
                }
            }
            catch (SmtpException ex)
            {
                throw new AlertSendException("The mail server " + server.Host + " did not take the message: " + AlertText.Plain(ex.InnerException != null ? ex.InnerException.Message : ex.Message, 200));
            }
            catch (Exception ex)
            {
                if (ex is AlertSendException) throw;
                throw new AlertSendException("The message could not be sent through " + server.Host + ": " + AlertText.Plain(ex.Message, 200));
            }
        }
    }
}
