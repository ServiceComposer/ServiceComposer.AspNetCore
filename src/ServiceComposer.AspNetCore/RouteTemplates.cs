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
    internal static IEqualityComparer<string> SameRoute { get; } = new SameRouteComparer();

    sealed class SameRouteComparer : IEqualityComparer<string>
    {
        public bool Equals(string? x, string? y) =>
            ReferenceEquals(x, y) || (x is not null && y is not null && Canonicalize(x) == Canonicalize(y));

        public int GetHashCode(string template) => Canonicalize(template).GetHashCode(StringComparison.Ordinal);
    }

    static string Canonicalize(string template)
    {
        var pattern = RoutePatternFactory.Parse(template);
        return string.Join("/", pattern.PathSegments.Select(segment => string.Concat(segment.Parts.Select(CanonicalizePart))));
    }

    static string CanonicalizePart(RoutePatternPart part) => part switch
    {
        RoutePatternLiteralPart literal => literal.Content.ToLowerInvariant(),
        RoutePatternSeparatorPart separator => separator.Content,
        RoutePatternParameterPart parameter => "{"
            + (parameter.IsCatchAll ? (parameter.EncodeSlashes ? "*" : "**") : "")
            + parameter.Name.ToLowerInvariant()
            + string.Concat(parameter.ParameterPolicies.Select(policy => ":" + policy.Content))
            + (parameter.IsOptional ? "?" : "")
            + (parameter.Default is { } defaultValue ? "=" + defaultValue : "")
            + "}",
        _ => throw new ArgumentOutOfRangeException(nameof(part))
    };
}
