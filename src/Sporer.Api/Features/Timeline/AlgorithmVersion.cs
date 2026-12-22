using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Sporer.Timeline;

namespace Sporer.Api.Features.Timeline;

/// <summary>
/// Names the algorithm that produced the stored timeline: the version of the detection code plus a fingerprint of the
/// thresholds it ran with. When the name changes, what is stored is out of date and the whole history is processed again. The thresholds
/// are the configured ones: a distance for a trip that the owner has set (<c>app_setting</c>, see <c>SettingsStore</c>) is put over the
/// configured one when the trips are worked out, and is no part of the fingerprint, so changing it rebuilds nothing.
/// </summary>
public static class AlgorithmVersion
{
    /// <summary>
    /// Bump this when the detection code changes in a way that changes its output. Version 2 added the nights, homes and trips
    /// that are derived from the segments: the options for them change the thresholds' fingerprint anyway, and the bump says
    /// that the code changed, so that the first start after the upgrade rebuilds everything once. Version 3 added buses and trains
    /// (and the owner's choice of a move's mode): the same holds for their thresholds. Version 4 cuts a move into legs where the way of
    /// travelling changes, and tells a bus from a drive by the bus stops at its ends.
    /// </summary>
    public const int CodeVersion = 4;

    /// <summary><c>"{CodeVersion}:{first 12 hex digits of the SHA-256 of the options as JSON}"</c>.</summary>
    public static string Compute(DetectionOptions options)
    {
        var json = JsonSerializer.Serialize(options);
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(json)));
        return $"{CodeVersion}:{hash[..12]}";
    }
}
