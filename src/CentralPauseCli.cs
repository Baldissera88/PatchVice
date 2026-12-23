namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;

    // PatchVice.exe /central /pause [/reason <text>] [/until <yyyy-MM-ddTHH:mm>] [/ring <name>]...
    // PatchVice.exe /central /resume
    public static class CentralPauseCli
    {
        const int Tries = 3;

        public static string Usage()
        {
            return "  PatchVice.exe /central /pause [/reason <text>] [/until <yyyy-MM-ddTHH:mm>] [/ring Pilot|Early|Broad]...\r\n" +
                   "                                             pauses Smart updates on the PCs that read the hold list\r\n" +
                   "  PatchVice.exe /central /resume     ends the pause";
        }

        static string Word(string a) { return (a ?? "").Trim().TrimStart('-', '/').ToLowerInvariant(); }

        public static bool Handles(string[] args)
        {
            return args != null && args.Length > 1 && (Word(args[1]) == "pause" || Word(args[1]) == "resume");
        }

        public sealed class Options
        {
            public bool Resume;
            public string Reason = "";
            // Local time.
            public DateTime? Until;
            public readonly List<Ring> Rings = new List<Ring>();
            public string Error;
        }

        public static Options Parse(string[] args, DateTime now)
        {
            Options o = new Options();
            o.Resume = Word(args[1]) == "resume";
            for (int i = 2; i < args.Length && o.Error == null; i++)
            {
                string name = Word(args[i]);
                string next = i + 1 < args.Length ? args[i + 1] : null;
                if (o.Resume) o.Error = "/resume takes nothing after it.";
                else if (name != "reason" && name != "until" && name != "ring") o.Error = "PatchVice does not know \"" + args[i] + "\" after /pause.";
                else if (next == null) o.Error = "/" + name + " needs a value.";
                else
                {
                    i++;
                    if (name == "reason")
                    {
                        if (next.Trim().Length > HoldFeed.MaxReasonLength || HoldFeed.HasControl(next)) o.Error = "/reason is at most " + HoldFeed.MaxReasonLength + " characters on one line.";
                        else o.Reason = next.Trim();
                    }
                    else if (name == "until")
                    {
                        DateTime t;
                        if (!DateTime.TryParseExact(next, "yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out t)) o.Error = "/until is a time like 2026-12-28T08:00.";
                        else if (t <= now) o.Error = "/until must be later than now.";
                        else o.Until = DateTime.SpecifyKind(t, DateTimeKind.Local);
                    }
                    else
                    {
                        Ring ring;
                        if (!Enum.TryParse<Ring>(next, true, out ring) || !string.Equals(ring.ToString(), next, StringComparison.OrdinalIgnoreCase)) o.Error = "/ring is Pilot, Early or Broad.";
                        else o.Rings.Add(ring);
                    }
                }
            }
            return o;
        }

        static string Me()
        {
            Account a = CentralAuth.Current;
            if (a != null && a.SignedIn && !string.IsNullOrEmpty(a.Upn)) return a.Upn;
            return Environment.UserDomainName + "\\" + Environment.UserName;
        }

        public static int Run(string[] args, CentralCli.Deps deps, Action<string> say, DateTime now)
        {
            Options o = Parse(args, now);
            if (o.Error != null) { say("PatchVice: " + o.Error); say(Usage()); return PatchCli.ExitFailed; }
            string location = deps.Store();
            if (string.IsNullOrEmpty(location)) { say("No central store is set. Set the policy CentralStore, or set it in PatchVice."); return PatchCli.ExitFailed; }
            if (CentralLocation.KindOf(location) == CentralLocationKind.Invalid)
            {
                say("The address of the central store cannot be used. " + CentralLocation.WhatIsAllowed);
                return PatchCli.ExitFailed;
            }
            try
            {
                ICentralStore store = deps.Open(location);
                if (store == null) { say("Not signed in to the storage account. Sign in to the central store in PatchVice first."); return PatchCli.ExitFailed; }
                CentralActions.RefuseWhenReadOnly();
                HoldPause first = null;
                for (int attempt = 1; ; attempt++)
                {
                    try { return Write(store, o, say, now.ToUniversalTime(), attempt, ref first); }
                    // Somebody saved in between: what they wrote is read again and kept.
                    catch (CentralConflictException) { if (attempt >= Tries) throw; }
                }
            }
            catch (CentralException ex) { say("PatchVice: " + ex.Message); }
            catch (InvalidOperationException ex) { say("PatchVice: " + ex.Message); }
            return PatchCli.ExitFailed;
        }

        static int Write(ICentralStore store, Options o, Action<string> say, DateTime nowUtc, int attempt, ref HoldPause first)
        {
            HoldDraft draft = new HoldDraft();
            draft.Load(store);
            // 1.6 review: the holds somebody saved in between are kept, but a pause that somebody set or ended in between is theirs:
            // this command neither ends nor replaces what the person who typed it has not seen.
            if (attempt == 1) first = draft.Base.Pause;
            else if (!HoldPause.Same(first, draft.Base.Pause))
            {
                say("PatchVice: somebody else changed the pause at the same moment. Nothing was changed. " +
                    (draft.Base.Pause == null ? "Updates are not paused now." : "Now: " + CentralPause.Sentence(draft.Base.Pause, nowUtc.ToLocalTime())) + " Run the command again if you still want it.");
                return PatchCli.ExitFailed;
            }
            if (o.Resume)
            {
                if (draft.Problem != null)
                {
                    say("PatchVice: " + draft.Problem + " Nothing was changed. Open Central in PatchVice.");
                    return PatchCli.ExitFailed;
                }
                if (draft.Base.Pause == null) { say("Updates are not paused."); return PatchCli.ExitOk; }
                CentralPause.Save(store, draft, null, nowUtc);
                say("The pause has ended. PCs install again from their next Smart updates run.");
                return PatchCli.ExitOk;
            }
            string problem = draft.Problem;
            DateTime? until = o.Until.HasValue ? (DateTime?)o.Until.Value.ToUniversalTime() : null;
            HoldPause pause = CentralPause.Make(o.Rings, o.Reason, Me(), until, nowUtc);
            HoldPause had = HoldPause.At(draft.Base.Pause, nowUtc);
            string kept = draft.ReplaceText;
            CentralPause.Save(store, draft, pause, nowUtc);
            if (problem != null) say("The hold list in the store could not be read and was replaced. " + kept + " " + problem); // 1.6 review
            if (had != null) say("This replaces the pause that was set. Before: " + CentralPause.Sentence(had, nowUtc.ToLocalTime())); // 1.6 review
            say(CentralPause.Sentence(pause, nowUtc.ToLocalTime()));
            say(CentralPause.What);
            return PatchCli.ExitOk;
        }
    }
}
