using System.Globalization;
using FastEndpoints;
using Sporer.Api.Features.Day;
using Sporer.Api.Features.Timeline;
using Sporer.Api.Features.Trips;
using Sporer.Timeline;

namespace Sporer.Api.Features.Recap;

/// <summary>
/// <c>GET /api/recap?from=yyyy-MM-dd&amp;to=yyyy-MM-dd</c>, or <c>GET /api/recap?all=true</c>: what a stretch of local days, or the whole
/// timeline, adds up to, for the recap view. Only numbers, with no line to draw, so a period has no limit of days. Reads only, as the
/// range does; <c>state</c> says whether more is on its way. What each number means is written in <see cref="Recap.Build"/>.
/// </summary>
internal sealed class GetRecapEndpoint(RecapStore store, TripStore trips, ProcessingQueue queue, DetectionOptions options)
    : EndpointWithoutRequest<RecapResponse>
{
    /// <summary>The earliest and the latest date a period may name: those the rest of the API takes (see the trip edits).</summary>
    private static readonly DateOnly Earliest = new(1970, 1, 1);

    private static readonly DateOnly Latest = new(2099, 12, 31);

    public override void Configure()
    {
        Get("recap");
        AllowAnonymous();
    }

    public override async Task HandleAsync(CancellationToken ct)
    {
        DateOnly from, to;
        if (Query<string>("all", isRequired: false) is { } all)
        {
            if (all != "true")
            {
                ValidationFailures.Add(new("all", "all must be true, or left out to give from and to."));
                await Send.ErrorsAsync(400, ct);
                return;
            }

            // All time is the whole timeline; an empty one is today, which has nothing in it.
            var (first, last) = await store.SpanAsync(ct);
            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            (from, to) = (first ?? today, last ?? today);
        }
        else if (!TryParse(Query<string>("from", isRequired: false), "from", out from) | !TryParse(Query<string>("to", isRequired: false), "to", out to))
        {
            await Send.ErrorsAsync(400, ct);
            return;
        }
        else if (to < from)
        {
            ValidationFailures.Add(new("range", "from must not be after to."));
            await Send.ErrorsAsync(400, ct);
            return;
        }

        // Asked before the data is read, as the range does.
        var pending = await queue.HasPendingWorkAsync(DaySpan.Of(from, null).FromUtc, DaySpan.Of(to, null).ToUtc, ct);

        var rows = await store.ReadAsync(from, to, ct);
        var stored = await trips.ListAsync(ct);
        var homes = await trips.ListHomesAsync(ct);

        await Send.OkAsync(Recap.Build(from, to, pending ? "pending" : "done", rows, stored, homes, options.HomeRadiusMeters), ct);
    }

    private bool TryParse(string? text, string name, out DateOnly date)
    {
        if (DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date)
            && date >= Earliest && date <= Latest)
            return true;

        ValidationFailures.Add(new(name, text is null
            ? $"{name} is required: a calendar date written yyyy-MM-dd (or all=true)."
            : $"{name} must be a calendar date written yyyy-MM-dd, from 1970 to 2099."));
        return false;
    }
}
