namespace PatchVice.Tests
{
    using System;

    // Every page of the sidebar is in the build, is a ToolPage and has the id, title and hint that the registry says.
    public static class PagesTests
    {
        public static void TestPagesAreToolPages()
        {
            foreach (PageInfo p in PageRegistry.All)
            {
                if (p.Id == PageIds.Settings) continue;
                Type t = Type.GetType("PatchVice." + p.ClassName, false);
                T.Check(t != null && typeof(ToolPage).IsAssignableFrom(t), "pages: " + p.ClassName + " derives from ToolPage");
                T.Check(t != null && t.GetConstructor(Type.EmptyTypes) != null, "pages: " + p.ClassName + " has a public parameterless constructor");
            }
        }

        public static void TestPagesStart()
        {
            if (Type.GetType("Mono.Runtime") != null && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY")))
            {
                T.Skip("PagesTests: no display, the pages are not made");
                return;
            }
            if (Fonts.Ui == null) Fonts.Init();
            foreach (PageInfo p in PageRegistry.All)
            {
                if (p.Id == PageIds.Settings) continue;
                string problem;
                ToolPage page = PageRegistry.Create(p, null, out problem);
                T.Check(page != null && problem == null, "pages: " + p.Id + " starts: " + problem);
                if (page == null) continue;
                T.Equal(p.Id, page.Id, "pages: id of " + p.ClassName);
                T.Equal(p.Title, page.Title, "pages: title of " + p.Id);
                T.Equal(p.Hint, page.Hint, "pages: hint of " + p.Id);
                page.Dispose();
            }
        }
    }
}
