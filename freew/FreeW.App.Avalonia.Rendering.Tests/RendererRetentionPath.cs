using System.Diagnostics;
using System.Reflection;

namespace FreeW.App.Avalonia.Rendering.Tests;

// A bounded diagnostic over this test's known owned roots, only after the unchanged GC oracle
// has observed a live target. No static/global heap enumeration, getters, dumps or history edits.
internal static class RendererRetentionPath
{
    internal static string QueueFacts(object ownedWindow)
    {
        var facts = new Dictionary<string, object?>();
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var queue = new Queue<(object Value, string Path, int Depth)>(); queue.Enqueue((ownedWindow, "ownedWindow", 0));
        var nodes = 0;
        while (queue.TryDequeue(out var item) && ++nodes <= 32)
        {
            if (!seen.Add(item.Value)) continue;
            for (var type = item.Value.GetType(); type is not null; type = type.BaseType)
            foreach (var field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            {
                try
                {
                    var value = field.GetValue(item.Value); var path = item.Path + "." + field.Name;
                    if (value is bool or int or long or uint or ulong) facts[path] = value;
                    else if (value is not null && item.Depth < 5 && !field.FieldType.IsArray
                        && (field.Name.Contains("queue", StringComparison.OrdinalIgnoreCase)
                            || field.Name.Contains("measure", StringComparison.OrdinalIgnoreCase)
                            || field.Name.Contains("arrange", StringComparison.OrdinalIgnoreCase)
                            || field.Name.Contains("layout", StringComparison.OrdinalIgnoreCase)
                            || field.Name.Contains("topLevelHost", StringComparison.OrdinalIgnoreCase)
                            || item.Path.Contains("queue", StringComparison.OrdinalIgnoreCase)))
                        queue.Enqueue((value, path, item.Depth + 1));
                }
                catch (Exception error) when (error is ArgumentException or FieldAccessException or NotSupportedException) { }
            }
        }
        facts["boundedNodes"] = nodes;
        return System.Text.Json.JsonSerializer.Serialize(facts);
    }

    internal static string Describe(object? target, params (string Name, object Root)[] roots)
    {
        if (target is null) return "target already collected";
        const int nodeLimit = 20000, edgeLimit = 100000, depthLimit = 24, arrayLimit = 256;
        var time = Stopwatch.StartNew(); var nodes = 0; var edges = 0; var truncated = false;
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var queue = new Queue<(object Value, string Path, int Depth)>();
        foreach (var root in roots) queue.Enqueue((root.Root, root.Name, 0));
        while (queue.TryDequeue(out var item))
        {
            if (++nodes > nodeLimit || edges >= edgeLimit || time.Elapsed > TimeSpan.FromSeconds(2)) { truncated = true; break; }
            if (ReferenceEquals(item.Value, target)) return $"strong field path: {item.Path}; nodes={nodes}, edges={edges}";
            var type = item.Value.GetType();
            if (item.Depth >= depthLimit) { truncated = true; continue; }
            if (type.IsPrimitive || type.IsEnum || item.Value is string or Type or MemberInfo or WeakReference
                || type.FullName?.Contains("ConditionalWeakTable", StringComparison.Ordinal) == true) continue;
            if (!type.IsValueType && !seen.Add(item.Value)) continue;
            if (item.Value is Array array)
            {
                var element = type.GetElementType();
                if (element?.IsPrimitive == true || element?.IsEnum == true) continue;
                if (array.Rank != 1) continue;
                var count = Math.Min(array.Length, arrayLimit); if (array.Length > count) truncated = true;
                for (var index = 0; index < count; index++) Enqueue(array.GetValue(index), $"{item.Path}[{index}]", item.Depth + 1);
                continue;
            }
            for (var owner = type; owner is not null && edges < edgeLimit; owner = owner.BaseType)
            {
                foreach (var field in owner.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    if (field.FieldType.IsPointer || field.FieldType.IsByRefLike || field.FieldType.IsPrimitive || field.FieldType.IsEnum) continue;
                    try { Enqueue(field.GetValue(item.Value), $"{item.Path}.{owner.Name}::{field.Name}", item.Depth + 1); }
                    catch (Exception error) when (error is ArgumentException or FieldAccessException or NotSupportedException) { }
                }
            }
        }
        return $"no field path found within owned roots; nodes={nodes}, edges={edges}, truncated={truncated}; weak/conditional tables excluded";

        void Enqueue(object? value, string path, int depth)
        {
            if (value is not null && ++edges <= edgeLimit) queue.Enqueue((value, path, depth));
        }
    }
}
