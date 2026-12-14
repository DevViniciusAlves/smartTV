using System.Collections.Generic;
using System.Linq;

namespace SmartTV.Core.Models;

/// <summary>
/// Represents one of the supported streaming platforms in the SmartTV launcher.
/// </summary>
public sealed record StreamProfile(
    string Id,
    string Name,
    string Subtitle,
    string Url,
    bool UseTvUserAgent,
    string AccentColor)
{
    /// <summary>
    /// The exact 6 streaming services supported by SmartTV (matching shared/protocol.json).
    /// </summary>
    public static IReadOnlyList<StreamProfile> All { get; } = new List<StreamProfile>
    {
        new(
            Id: "youtube",
            Name: "YouTube",
            Subtitle: "Modo TV",
            Url: "https://www.youtube.com/tv",
            UseTvUserAgent: true,
            AccentColor: "#FF0000"),
        new(
            Id: "netflix",
            Name: "Netflix",
            Subtitle: "Séries e Filmes",
            Url: "https://www.netflix.com/browse",
            UseTvUserAgent: false,
            AccentColor: "#E50914"),
        new(
            Id: "prime",
            Name: "Prime Video",
            Subtitle: "Amazon Originals",
            Url: "https://www.primevideo.com",
            UseTvUserAgent: false,
            AccentColor: "#00A8E1"),
        new(
            Id: "disney",
            Name: "Disney+",
            Subtitle: "Disney, Pixar, Marvel",
            Url: "https://www.disneyplus.com",
            UseTvUserAgent: false,
            AccentColor: "#113CCF"),
        new(
            Id: "max",
            Name: "Max",
            Subtitle: "HBO e Filmes",
            Url: "https://play.max.com",
            UseTvUserAgent: false,
            AccentColor: "#002BE7"),
        new(
            Id: "kick",
            Name: "Kick",
            Subtitle: "Ao vivo",
            Url: "https://kick.com",
            UseTvUserAgent: false,
            AccentColor: "#53FC18")
    };

    /// <summary>
    /// Looks up a stream profile by its identifier (case-insensitive).
    /// </summary>
    public static StreamProfile? GetById(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
            return null;

        return All.FirstOrDefault(s => string.Equals(s.Id, id, System.StringComparison.OrdinalIgnoreCase));
    }
}
