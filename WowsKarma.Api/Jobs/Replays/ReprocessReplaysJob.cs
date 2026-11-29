using Microsoft.EntityFrameworkCore;
using WowsKarma.Api.Data.Models.Replays;
using WowsKarma.Api.Data;

namespace WowsKarma.Api.Jobs;

internal sealed class ReprocessReplaysJob(ApiDbContext context, ReprocessReplayJob replayJob, ILogger<ReprocessReplaysJob> logger) : QuartzJob<ReprocessReplaysArguments>
{
	protected override async Task ExecuteAsync(ReprocessReplaysArguments arguments, CancellationToken ct)
	{
		(DateTime? start, DateTime? end) = (arguments.Start, arguments.End);
		logger.LogWarning("Started reprocessing all replays between {start:g} and {end:g}", start, end);

		var replayStubs = await context.Posts.Include(static p => p.Replay)
			.Where(r => r.Replay != null && r.CreatedAt >= start && r.CreatedAt <= end)
			.Select(static p => new Replay
				{
					Id = p.Replay.Id,
					BlobName = p.Replay.BlobName,
					PostId = p.Id
				})
			.ToArrayAsync(ct);

		logger.LogWarning("Database readout complete. {count} replays will be reprocessed.", replayStubs.Length);

		List<Replay> replays = [];

		foreach (Replay replay in replayStubs)
		{
			if (await replayJob.ReprocessReplayAsync(replay, ct) is { } r)
			{
				replays.Add(r);
			}
		}

		logger.LogWarning("Finished file reprocessing of {count} replays. Saving to database...", replayStubs.Length);

		context.UpdateRange(replays);
		await context.SaveChangesAsync(ct);

		logger.LogWarning("Replay Files reprocessing complete! Reprocessed {count} replays total.", replayStubs.Length);
	}
}
