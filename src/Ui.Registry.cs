namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Reflection;

    // One page of the sidebar.
    public sealed class PageInfo
    {
        public string Id, Title, Group, ClassName, Hint, Keywords, Keys;   // Keys: "Alt+1" or null
        public Glyph Glyph;
        public string HiddenByPolicy;                                      // a PolicyNames value, or null

        public PageInfo(string id, string title, string group, string className, Glyph glyph, string keys, string hiddenByPolicy, string hint, string keywords)
        {
            Id = id;
            Title = title;
            Group = group;
            ClassName = className;
            Glyph = glyph;
            Keys = keys;
            HiddenByPolicy = hiddenByPolicy;
            Hint = hint;
            Keywords = keywords;
        }
    }

    // Every page in sidebar order. Pages are found by class name when they are first shown, so this file compiles before
    // the pages exist: a page that is missing or fails to start is a greyed row, never a crash.
    public static class PageRegistry
    {
        public static readonly PageInfo[] All =
        {
            new PageInfo(PageIds.Home, "Home", PageGroups.Start, "HomePage", Glyph.Home, "Alt+1", null,
                "This PC at a glance: model, BIOS, what is new for it and the last installs.", "start overview status model bios"),
            new PageInfo(PageIds.Updates, "Updates", PageGroups.Updates, "UpdatesPage", Glyph.Download, "Alt+2", null,
                "Find the BIOS, driver, firmware and software updates for this PC and install them.", "scan bios firmware install dell hp lenovo"),
            new PageInfo(PageIds.Smart, "Smart updates", PageGroups.Updates, "SmartPage", Glyph.Reload, null, null,
                "Drivers and BIOS kept current by themselves, with one restart window. What waits, and why.", "smart auto automatic schedule restart window ring health hold rollout"),
            new PageInfo(PageIds.Compare, "Compare", PageGroups.Updates, "ComparePage", Glyph.Merge, null, null,
                "PatchVice against Dell Command Update, HP Image Assistant and Lenovo tools: what each finds, and how to switch to PatchVice.", "compare vendor dell command update hp image assistant lenovo thin installer vantage system update switch replace"),
            new PageInfo(PageIds.Drivers, "Drivers", PageGroups.Updates, "DriversPage", Glyph.Rows, "Alt+3", null,
                "The drivers installed on this PC, and which ones the vendor has a newer version of.", "inventory hardware pnp version date"),
            new PageInfo(PageIds.BiosSettings, "BIOS settings", PageGroups.Updates, "BiosSettingsPage", Glyph.Shield, null, null,
                "The BIOS settings of this PC (Secure Boot, virtualization, USB and network boot) against what your administrator wants.", "bios secure boot tpm virtualization vtd wake lan thunderbolt policy firmware settings"),
            new PageInfo(PageIds.Software, "Software", PageGroups.Updates, "SoftwarePage", Glyph.Apps, "Alt+4", null,
                "Vendor software and utilities for this PC, with their versions.", "vendor utilities applications docks"),
            new PageInfo(PageIds.History, "History", PageGroups.Updates, "HistoryPage", Glyph.Search, "Alt+5", null,
                "What PatchVice installed on this PC, when, and how it ended.", "log installs results reports export"),
            new PageInfo(PageIds.Fleet, "Fleet", PageGroups.Admin, "FleetPage", Glyph.Cloud, "Alt+6", PolicyNames.DisableGraphSignIn,
                "Intune devices by vendor and model, with their BIOS version against the newest one.", "intune graph devices tenant approvals"),
            // 1.5 (I)
            new PageInfo(PageIds.Central, "Central", PageGroups.Admin, "CentralPage", Glyph.Server, null, null,
                "All PCs in one place: their reports, approvals, holds and settings, with roles that the store enforces.", "central store azure share reports approve approval hold settings groups roles entra setup"),
            // 1.5 (C)
            new PageInfo(PageIds.Remote, "Remote PC", PageGroups.Admin, "RemotePage", Glyph.Computer, null, null,
                "Another PC on your network: what waits there and why, its history and log, and Check now.", "remote computer connect unc admin share status check now"),
            new PageInfo(PageIds.Packages, "Packages", PageGroups.Admin, "PackagesPage", Glyph.Package, "Alt+7", null,
                "Make a BIOS update an Intune app, a driver pack for Configuration Manager, or a remediation script.", "intunewin win32 sccm driver pack remediation"),
            new PageInfo(PageIds.Settings, "Settings", PageGroups.Bottom, "SettingsPage", Glyph.Gear, "Ctrl+,", null,
                "Look, files, updates, privacy and the settings of each tool.", "options preferences theme policy")
        };

        public static PageInfo Find(string id)
        {
            if (id == null) return null;
            foreach (PageInfo p in All) if (p.Id == id) return p;
            return null;
        }

        // The page that opens with a key like "Alt+3", or null.
        public static PageInfo ForKey(string keys)
        {
            if (keys == null) return null;
            foreach (PageInfo p in All) if (p.Keys == keys) return p;
            return null;
        }

        static Type FindClass(PageInfo p)
        {
            if (p == null || string.IsNullOrEmpty(p.ClassName)) return null;
            try { return Type.GetType("PatchVice." + p.ClassName, false); }
            catch (Exception) { return null; }
        }

        // An administrator turned the page off: it is not in the sidebar at all.
        public static bool HiddenByPolicy(PageInfo p)
        {
            return p != null && p.HiddenByPolicy != null && Policy.IsOn(p.HiddenByPolicy);
        }

        // The class is there and no policy hides the page.
        public static bool Available(PageInfo p)
        {
            return p != null && FindClass(p) != null && !HiddenByPolicy(p);
        }

        // Why a page is not available, or null.
        public static string Problem(PageInfo p)
        {
            if (p == null) return "This page is not known.";
            if (HiddenByPolicy(p)) return p.Title + " is turned off by your organization.";
            if (FindClass(p) == null) return p.Title + ": Not available in this build.";
            return null;
        }

        // Makes the page. On a problem it returns null and says why; it never throws.
        public static ToolPage Create(PageInfo p, IAppHost host, out string problem)
        {
            problem = Problem(p);
            if (problem != null) return null;
            try
            {
                object o = Activator.CreateInstance(FindClass(p));
                ToolPage page = o as ToolPage;
                if (page == null)
                {
                    problem = p.Title + ": the page class is not a page.";
                    return null;
                }
                page.Host = host;
                return page;
            }
            catch (Exception ex)
            {
                Exception inner = ex;
                TargetInvocationException tie = ex as TargetInvocationException;
                if (tie != null && tie.InnerException != null) inner = tie.InnerException;
                problem = p.Title + " could not start: " + inner.Message;
                return null;
            }
        }
    }

    // Which page opens a file or a folder.
    public static class FileRoutes
    {
        public static string PageFor(string path)
        {
            if (string.IsNullOrEmpty(path)) return PageIds.Home;
            string ext = Path.GetExtension(path.Trim().Trim('"')).ToLowerInvariant();
            if (ext == ".intunewin") return PageIds.Packages;
            return PageIds.Home;
        }
    }

    // The ISettingsSection classes that feature packages provide, in the order the Settings page shows them.
    public static class SettingsRegistry
    {
        public static readonly string[] Sections = { "PcUpdateSettings", "SignInSettings" };

        // The sections that exist in this build. A missing or broken class is left out.
        public static List<ISettingsSection> Create()
        {
            List<ISettingsSection> list = new List<ISettingsSection>();
            foreach (string name in Sections)
            {
                try
                {
                    Type t = Type.GetType("PatchVice." + name, false);
                    if (t == null) continue;
                    ISettingsSection s = Activator.CreateInstance(t) as ISettingsSection;
                    if (s != null) list.Add(s);
                }
                catch (Exception) { }
            }
            return list;
        }
    }

    // Classes with "public static void Init()", called once at start-up before the window shows.
    public static class StartupHooks
    {
        public static readonly string[] Classes = { "ClassicHooks" };

        // Returns the names of the hooks that threw, so the Activity panel can say so.
        public static List<string> Run()
        {
            List<string> failed = new List<string>();
            foreach (string name in Classes)
            {
                try
                {
                    Type t = Type.GetType("PatchVice." + name, false);
                    if (t == null) continue;
                    MethodInfo m = t.GetMethod("Init", BindingFlags.Public | BindingFlags.Static, null, Type.EmptyTypes, null);
                    if (m != null) m.Invoke(null, null);
                }
                catch (Exception) { failed.Add(name); }
            }
            return failed;
        }
    }
}
