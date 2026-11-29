using WowsKarma.Api.Services;

namespace WowsKarma.Api.Jobs;

internal sealed class FetchReplayPlayersJob(PlayerService players) : QuartzJob<uint[]>
{
	protected override async Task ExecuteAsync(uint[] playerIds, CancellationToken ct)
	{
		foreach (uint id in playerIds.AsParallel().WithCancellation(ct))
		{
			await players.GetPlayerAsync(id, includeRelated: false, includeClanInfo: false, ct: ct);
		}
	}
}
