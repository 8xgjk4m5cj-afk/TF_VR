// Runs every method marked [Test]. Exit code 0 = all passed.
//   dotnet run --project Server/TFVR.Tests              all tests
//   dotnet run --project Server/TFVR.Tests -- reload    only tests whose (group's) name contains "reload"
using System;
using System.Diagnostics;
using System.Linq;
using System.Reflection;

namespace TFVR.Tests
{
    /// <summary>A static, parameterless method that throws (usually through <see cref="Check"/>) when something is wrong.</summary>
    [AttributeUsage(AttributeTargets.Method)]
    internal sealed class TestAttribute : Attribute
    {
        public readonly string Says;
        /// <param name="says">What the player would notice, in plain words.</param>
        public TestAttribute(string says) { Says = says; }
    }

    internal sealed class TestFailed : Exception { public TestFailed(string message) : base(message) { } }

    internal static class Check
    {
        public static void That(bool ok, string problem) { if (!ok) throw new TestFailed(problem); }
        public static void Equal<T>(T expected, T actual, string what) =>
            That(Equals(expected, actual), $"{what}: expected {expected}, got {actual}");
        public static void Near(float expected, float actual, float tolerance, string what) =>
            That(Math.Abs(expected - actual) <= tolerance, $"{what}: expected {expected} (+/- {tolerance}), got {actual}");
    }

    internal static class Program
    {
        private static int Main(string[] args)
        {
            var tests = Assembly.GetExecutingAssembly().GetTypes()
                .SelectMany(t => t.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
                .Select(m => (method: m, test: m.GetCustomAttribute<TestAttribute>()))
                .Where(x => x.test != null)
                .Where(x => args.Length == 0 || args.Any(a => (x.method.DeclaringType.Name + "." + x.method.Name).Contains(a, StringComparison.OrdinalIgnoreCase)))
                .OrderBy(x => x.method.DeclaringType.Name).ThenBy(x => x.method.Name).ToList();
            var failed = 0;
            foreach (var (method, test) in tests)
            {
                var clock = Stopwatch.StartNew();
                string problem = null;
                try { method.Invoke(null, null); }
                catch (TargetInvocationException e) { problem = e.InnerException is TestFailed f ? f.Message : e.InnerException?.ToString(); }
                if (problem != null) failed++;
                Console.ForegroundColor = problem == null ? ConsoleColor.Green : ConsoleColor.Red;
                Console.Write(problem == null ? "PASS  " : "FAIL  ");
                Console.ResetColor();
                Console.WriteLine($"{method.DeclaringType.Name}.{method.Name} ({clock.Elapsed.TotalSeconds:0.0} s): {test.Says}");
                if (problem != null) Console.WriteLine("      " + problem);
            }
            Console.WriteLine();
            Console.WriteLine(failed == 0 ? $"All {tests.Count} tests passed." : $"{failed} of {tests.Count} tests FAILED.");
            return failed == 0 && tests.Count > 0 ? 0 : 1;
        }
    }
}
