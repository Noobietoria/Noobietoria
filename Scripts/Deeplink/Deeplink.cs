using System;
using System.Text.RegularExpressions;

namespace Noobietoria.Deeplink;

public enum DeeplinkKind { Play, Auth }

/// <summary>Link hợp lệ: noobietoria://play?game=ID hoặc noobietoria://auth?code=MÃ.</summary>
public sealed record Deeplink(DeeplinkKind Kind, string Value)
{
    private static readonly Regex Pattern = new(
        @"\Anoobietoria://(?:(?<play>play)/?\?game=(?<game>[a-z0-9-]{1,40})|(?<auth>auth)/?\?code=(?<code>[A-Za-z0-9_-]{20,100}))\z",
        RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));

    /// <summary>Link đến từ bên ngoài nên chỉ nhận đúng mẫu, còn lại bỏ qua.</summary>
    public static Deeplink? Parse(string? text)
    {
        if (text is null || text.Length > 200) return null;
        var m = Pattern.Match(text);
        if (!m.Success) return null;
        return m.Groups["play"].Success
            ? new Deeplink(DeeplinkKind.Play, m.Groups["game"].Value)
            : new Deeplink(DeeplinkKind.Auth, m.Groups["code"].Value);
    }
}
