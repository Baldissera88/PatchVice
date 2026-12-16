namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.Reflection;

    public static class T
    {
        public static int Passed, Failed, Skipped;

        public static void Check(bool ok, string what)
        {
            if (ok) Passed++;
            else
            {
                Failed++;
                Console.WriteLine("FAIL: " + what);
            }
        }

        public static void Equal(object expected, object actual, string what)
        {
            Check(Equals(expected, actual), what + ": expected " + (expected ?? "null") + ", got " + (actual ?? "null"));
        }

        // For a test that needs a tool that is not here (msibuild, msiinfo, gcab).
        public static void Skip(string what)
        {
            Skipped++;
            Console.WriteLine("SKIP: " + what);
        }
    }

    public static class Harness
    {
        // Finds every public static class in PatchVice.Tests whose name ends in Tests, and calls
        //   - its public static void Run(), when it has one (the older pattern), and
        //   - every public static void method named Test* without parameters, in the order of their names.
        // A test file therefore needs no registration: put tests/<Name>Tests.cs in the folder and it is run.
        public static int Main(string[] args)
        {
            string only = args != null && args.Length > 0 ? args[0] : null;
            List<Type> classes = new List<Type>();
            foreach (Type t in typeof(Harness).Assembly.GetTypes())
            {
                if (t.Namespace != "PatchVice.Tests" || !t.IsPublic || !t.IsAbstract || !t.IsSealed) continue;
                if (!t.Name.EndsWith("Tests", StringComparison.Ordinal)) continue;
                if (only != null && t.Name.IndexOf(only, StringComparison.OrdinalIgnoreCase) < 0) continue;
                classes.Add(t);
            }
            classes.Sort(delegate (Type a, Type b) { return string.CompareOrdinal(a.Name, b.Name); });
            foreach (Type t in classes)
            {
                List<MethodInfo> methods = new List<MethodInfo>();
                MethodInfo run = t.GetMethod("Run", BindingFlags.Public | BindingFlags.Static, null, Type.EmptyTypes, null);
                if (run != null && run.ReturnType == typeof(void)) methods.Add(run);
                List<MethodInfo> named = new List<MethodInfo>();
                foreach (MethodInfo m in t.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
                {
                    if (!m.Name.StartsWith("Test", StringComparison.Ordinal) || m.ReturnType != typeof(void) || m.GetParameters().Length != 0) continue;
                    named.Add(m);
                }
                named.Sort(delegate (MethodInfo a, MethodInfo b) { return string.CompareOrdinal(a.Name, b.Name); });
                methods.AddRange(named);
                foreach (MethodInfo m in methods)
                {
                    try { m.Invoke(null, null); }
                    catch (TargetInvocationException ex)
                    {
                        T.Failed++;
                        Console.WriteLine("FAIL: " + t.Name + "." + m.Name + " threw " + (ex.InnerException ?? ex));
                    }
                }
            }
            Console.WriteLine(T.Passed + " passed, " + T.Failed + " failed" + (T.Skipped > 0 ? ", " + T.Skipped + " skipped" : ""));
            if (T.Failed == 0) Console.WriteLine("ALL TESTS PASSED");
            return T.Failed == 0 ? 0 : 1;
        }
    }
}
