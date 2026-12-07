// Copyright (c) 2025-2026 EchoPhase. Licensed under the BSD-3-Clause License.
// See the LICENCE file in the repository root for full licence text.

using System.Linq.Expressions;
using System.Reflection;
using EchoPhase.Types.Attributes;

namespace EchoPhase.Types.Extensions
{
    public static class MergeExtensions
    {
        public static void MergeFrom<T>(
            this T target,
            T source,
            params Expression<Func<T, object>>[] overrideFields
        )
        {
            if (target is null)
                throw new ArgumentNullException(nameof(target));
            if (source is null)
                throw new ArgumentNullException(nameof(source));

            var visited = new HashSet<object>();

            var overrideNames = overrideFields
                .Select(expr =>
                {
                    if (expr.Body is UnaryExpression unary && unary.Operand is MemberExpression member)
                        return member.Member.Name;
                    if (expr.Body is MemberExpression memberDirect)
                        return memberDirect.Member.Name;

                    throw new InvalidOperationException("Unsupported expression format");
                })
                .ToHashSet();

            MergeRecursive(target, source, visited, overrideNames);
        }

        private static void MergeRecursive(
            object target,
            object source,
            HashSet<object> visited,
            HashSet<string> overrideNames
        )
        {
            if (target == null || source == null || visited.Contains(target))
                return;

            visited.Add(target);

            var type = target.GetType();

            var props = type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(p => p.CanRead && p.CanWrite)
                .Where(p =>
                    overrideNames.Count > 0
                        ? overrideNames.Contains(p.Name)
                        : Attribute.IsDefined(p, typeof(MergeIfNullAttribute)) || Attribute.IsDefined(p, typeof(AlwaysMergeAttribute))
                );

            foreach (var prop in props)
            {
                object? targetValue = prop.GetValue(target);
                object? sourceValue = prop.GetValue(source);

                bool alwaysMerge = Attribute.IsDefined(prop, typeof(AlwaysMergeAttribute));

                if (alwaysMerge || (targetValue == null && sourceValue != null))
                {
                    prop.SetValue(target, sourceValue);
                }
                else if (prop.PropertyType.IsClass && prop.PropertyType != typeof(string) && sourceValue != null && targetValue != null)
                {
                    MergeRecursive(targetValue, sourceValue, visited, new HashSet<string>());
                }
            }
        }
    }
}
