using WowsKarma.Api.Services;
using WowsKarma.Api.Services.Replays;

namespace WowsKarma.Api.Jobs;

internal sealed class ReprocessReplayJob(ReplaysIngestService replays) : QuartzJob<Guid>
{
	protected override Task ExecuteAsync(Guid replayId, CancellationToken ct)
		=> replays.ReprocessReplayAsync(replayId, ct);
}

internal sealed record ReprocessReplaysArguments(DateTime? Start, DateTime? End);

internal sealed class ReprocessReplaysJob(ReplaysIngestService replays) : QuartzJob<ReprocessReplaysArguments>
{
	protected override Task ExecuteAsync(ReprocessReplaysArguments arguments, CancellationToken ct)
		=> replays.ReprocessAllReplaysAsync(arguments.Start, arguments.End, ct);
}

internal sealed record RenderMinimapArguments(Guid PostId, bool Force);

internal sealed class RenderMinimapJob(MinimapRenderingService minimaps) : QuartzJob<RenderMinimapArguments>
{
	protected override Task ExecuteAsync(RenderMinimapArguments arguments, CancellationToken ct)
		=> minimaps.RenderPostReplayMinimapAsync(arguments.PostId, arguments.Force, ct);
}

internal sealed record RenderMinimapsArguments(DateTime? Start, DateTime? End, bool Force);

internal sealed class RenderMinimapsJob(MinimapRenderingService minimaps) : QuartzJob<RenderMinimapsArguments>
{
	protected override Task ExecuteAsync(RenderMinimapsArguments arguments, CancellationToken ct)
		=> minimaps.ReprocessAllMinimapsAsync(arguments.Start, arguments.End, arguments.Force, ct);
}
