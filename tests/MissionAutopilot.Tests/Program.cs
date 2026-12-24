using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;

internal static class Program
{
    private static int Main(string[] args)
    {
        string Setting(string key) => Assembly.GetExecutingAssembly().GetCustomAttributes<AssemblyMetadataAttribute>().Single(a => a.Key == key).Value;
        string patched = Path.Combine(AppContext.BaseDirectory, "patched");
        GamePatcher.Patch(Setting("GameManaged"), Setting("BepInExCore"), patched);
        AssemblyLoadContext.Default.Resolving += (context, name) =>
        {
            string file = Path.Combine(patched, name.Name + ".dll");
            return File.Exists(file) ? context.LoadFromAssemblyPath(file) : null;
        };
        return RunTests(args.FirstOrDefault());
    }

    // Kept apart so nothing loads the game before the resolver is in place.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int RunTests(string filter)
    {
        int failed = 0, passed = 0;
        foreach (MethodInfo test in typeof(Tests).GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.DeclaredOnly))
        {
            if (filter != null && !test.Name.Contains(filter)) continue;
            try
            {
                test.Invoke(null, null);
                passed++;
                Console.WriteLine("ok    " + test.Name);
            }
            catch (TargetInvocationException exception)
            {
                failed++;
                Console.WriteLine("FAIL  " + test.Name + "\n" + exception.InnerException);
            }
        }
        Console.WriteLine($"{passed} passed, {failed} failed");
        return failed == 0 && passed > 0 ? 0 : 1;
    }
}
