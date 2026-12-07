// Copyright (c) 2025-2026 EchoPhase. Licensed under the BSD-3-Clause License.
// See the LICENCE file in the repository root for full licence text.

using EchoPhase.DAL.Scylla.Cql;
using EchoPhase.DAL.Scylla.Interfaces;

namespace EchoPhase.DAL.Scylla.Loggers
{
    public class ConsoleQueryLogger : IQueryLogger
    {
        private readonly bool _enableTiming;
        private readonly bool _formatCql;
        private readonly bool _includeParameterValues;

        /// <param name="includeParameterValues">
        /// Print bound values. Off by default: they may contain user data or secrets.
        /// </param>
        public ConsoleQueryLogger(bool enableTiming = true, bool formatCql = true, bool includeParameterValues = false)
        {
            _enableTiming = enableTiming;
            _formatCql = formatCql;
            _includeParameterValues = includeParameterValues;
        }

        public void LogQuery(string cql, Type resultType, object?[] parameters)
        {
            string timestamp = DateTime.Now.ToString("HH:mm:ss");
            Console.WriteLine($"[{timestamp}] Executing query (returning {resultType.Name})");

            if (parameters.Length > 0)
            {
                Console.WriteLine(_includeParameterValues
                    ? $"      Parameters: [{string.Join(", ", parameters)}]"
                    : $"      Parameters: {parameters.Length}");
            }

            string formattedCql = _formatCql ? CqlFormatter.Format(cql) : cql;
            Console.WriteLine(formattedCql);
        }

        public void LogQueryTiming(long elapsedMs)
        {
            if (_enableTiming)
            {
                Console.WriteLine($"      ✓ Executed in {elapsedMs}ms\n");
            }
        }

        public void LogError(string cql, Exception ex)
        {
            Console.WriteLine($"      ✗ Query failed: {ex.Message}");
            Console.WriteLine($"      Query: {cql}");
        }

        public void LogWarning(string message)
        {
            Console.WriteLine($"      ! {message}");
        }
    }
}
