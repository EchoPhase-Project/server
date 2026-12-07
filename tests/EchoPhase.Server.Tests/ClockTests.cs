// Copyright (c) 2025-2026 EchoPhase. Licensed under the BSD-3-Clause License.
// See the LICENCE file in the repository root for full licence text.

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace EchoPhase.Server.Tests
{
    /// <summary>
    /// The time comes from an injected TimeProvider: code that reads the
    /// system clock (DateTime.UtcNow and the like) cannot be tested with a
    /// fake time, and a review found it twice. The places below are allowed,
    /// each for its reason.
    /// </summary>
    public class ClockTests
    {
        private static readonly HashSet<string> Clock = new(StringComparer.Ordinal)
        {
            "DateTime.UtcNow", "DateTime.Now", "DateTimeOffset.UtcNow", "DateTimeOffset.Now",
        };

        /// <summary>Folders and files that may read the clock, and why.</summary>
        private static readonly string[] Allowed =
        [
            // Entity defaults: a service sets the times from its TimeProvider.
            "src/EchoPhase.DAL.Postgres/Models/",
            // The script functions now() and today(): the engine is pure and has no services.
            "src/EchoPhase.Scripting/Engine/Functions.Dates.cs",
            // Times printed for a person reading a console log, not stored.
            "src/EchoPhase.DAL.Scylla/Loggers/ConsoleQueryLogger.cs",
            "src/EchoPhase.Server/Middlewares/RequestLoggingMiddleware.cs",
        ];

        [Fact]
        public void TheCode_ReadsTheTimeFromATimeProvider()
        {
            string root = RepositoryRoot();
            var offenders = new List<string>();
            foreach (string file in Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories))
            {
                string relative = Path.GetRelativePath(root, file).Replace(Path.DirectorySeparatorChar, '/');
                if (relative.Contains("/bin/") || relative.Contains("/obj/") || relative.Contains("/Migrations/")
                    || Allowed.Any(a => relative.StartsWith(a, StringComparison.Ordinal)))
                    continue;

                var tree = CSharpSyntaxTree.ParseText(File.ReadAllText(file));
                foreach (var access in tree.GetRoot().DescendantNodes().OfType<MemberAccessExpressionSyntax>())
                {
                    string text = $"{access.Expression}.{access.Name}";
                    if (Clock.Contains(text))
                        offenders.Add($"{relative}:{access.GetLocation().GetLineSpan().StartLinePosition.Line + 1}: {text}");
                }
            }

            Assert.True(offenders.Count == 0,
                $"{offenders.Count} read(s) of the system clock; inject a TimeProvider:\n" + string.Join("\n", offenders));
        }

        private static string RepositoryRoot()
        {
            var directory = new DirectoryInfo(AppContext.BaseDirectory);
            while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "EchoPhase.slnx")))
                directory = directory.Parent;
            return directory?.FullName ?? throw new InvalidOperationException("EchoPhase.slnx not found above the test binaries.");
        }
    }
}
