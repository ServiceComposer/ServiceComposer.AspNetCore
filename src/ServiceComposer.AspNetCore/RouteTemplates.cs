#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.AspNetCore.Routing.Patterns;

namespace ServiceComposer.AspNetCore;

static class RouteTemplates
{
    // Compares templates by the requests they match: routing is case-insensitive and ignores a
    // trailing slash, so templates that differ only in that, e.g. "Orders/{id}" and "orders/{ID}/",
    // are the same route
    internal static IEqualityComparer<string> SameRoute { get; } = new SameRouteComparer(includeParameterNames: true);

    // Templates that differ only in parameter names, e.g. "orders/{id}" and "orders/{orderId}", match
    // the same requests too, but they can't be composed into one route: each component reads its own names
    internal static IEqualityComparer<string> SameRouteIgnoringParameterNames { get; } = new SameRouteComparer(includeParameterNames: false);

    sealed class SameRouteComparer(bool includeParameterNames) : IEqualityComparer<string>
    {
        public bool Equals(string? x, string? y) =>
            ReferenceEquals(x, y) || (x is not null && y is not null && Canonicalize(x, includeParameterNames) == Canonicalize(y, includeParameterNames));

        public int GetHashCode(string template) => Canonicalize(template, includeParameterNames).GetHashCode(StringComparison.Ordinal);
    }

    static string Canonicalize(string template, bool includeParameterNames)
    {
        var pattern = RoutePatternFactory.Parse(template);
        return string.Join("/", pattern.PathSegments.Select(segment => string.Concat(segment.Parts.Select(part => CanonicalizePart(part, includeParameterNames)))));
    }

    static string CanonicalizePart(RoutePatternPart part, bool includeParameterNames) => part switch
    {
        RoutePatternLiteralPart literal => literal.Content.ToLowerInvariant(),
        RoutePatternSeparatorPart separator => separator.Content,
        RoutePatternParameterPart parameter => "{"
            + (parameter.IsCatchAll ? (parameter.EncodeSlashes ? "*" : "**") : "")
            + (includeParameterNames ? parameter.Name.ToLowerInvariant() : "")
            + string.Concat(parameter.ParameterPolicies.Select(policy => ":" + policy.Content))
            + (parameter.IsOptional ? "?" : "")
            + (parameter.Default is { } defaultValue ? "=" + defaultValue : "")
            + "}",
        _ => throw new ArgumentOutOfRangeException(nameof(part))
    };
}
