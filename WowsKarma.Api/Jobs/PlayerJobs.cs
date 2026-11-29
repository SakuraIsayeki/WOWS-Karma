using WowsKarma.Api.Services;

namespace WowsKarma.Api.Jobs;

internal sealed class RecalculatePlayerMetricsJob(PlayerService players) : QuartzJob<uint>
{
	protected override Task ExecuteAsync(uint playerId, CancellationToken ct)
		=> players.RecalculatePlayerMetrics(playerId, ct);
}

internal sealed class FetchReplayPlayersJob(PlayerService players) : QuartzJob<uint[]>
{
	protected override Task ExecuteAsync(uint[] playerIds, CancellationToken ct)
		=> players.GetPlayersAsync(playerIds, includeRelated: false, includeClanInfo: false, ct: ct);
}
