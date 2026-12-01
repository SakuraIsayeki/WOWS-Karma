using Microsoft.EntityFrameworkCore;
using WowsKarma.Api.Data;
using WowsKarma.Api.Services;

namespace WowsKarma.Api.Jobs;

internal sealed class RecalculatePlayerMetricsJob(ApiDbContext context) : QuartzJob<uint>
{
	protected override async Task ExecuteAsync(uint playerId, CancellationToken ct)
	{
		Player? player = await context.Players.Include(p => p.PostsReceived).FirstOrDefaultAsync(p => p.Id == playerId, ct);

		if (ct.IsCancellationRequested || player is null)
		{
			return;
		}

		int oldSiteKarma = player.SiteKarma,
			oldPerformanceRating = player.PerformanceRating,
			oldTeamplayRating = player.TeamplayRating,
			oldCourtesyRating = player.CourtesyRating;

		try
		{
			SetPlayerMetrics(player, 0, 0, 0, 0);

			foreach (Post post in player.PostsReceived)
			{
				KarmaService.UpdatePlayerKarma(player, post.ParsedFlairs, null, post.NegativeKarmaAble);
				KarmaService.UpdatePlayerRatings(player, post.ParsedFlairs, null);
			}

			await context.SaveChangesAsync(ct);
		}
		catch (OperationCanceledException)
		{
			SetPlayerMetrics(player, oldSiteKarma, oldPerformanceRating, oldTeamplayRating, oldCourtesyRating);
			return;
		}
	}

	private static void SetPlayerMetrics(Player player, int site, int performance, int teamplay, int courtesy)
	{
		player.SiteKarma = site;
		player.PerformanceRating = performance;
		player.TeamplayRating = teamplay;
		player.CourtesyRating = courtesy;
	}
}
