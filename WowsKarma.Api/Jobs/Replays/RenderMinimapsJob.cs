using Microsoft.EntityFrameworkCore;
using WowsKarma.Api.Data;

namespace WowsKarma.Api.Jobs;

internal sealed class RenderMinimapsJob(ApiDbContext context, RenderMinimapJob minimaps, ILogger<RenderMinimapsJob> logger) : QuartzJob<RenderMinimapsArguments>
{
	protected override async Task ExecuteAsync(RenderMinimapsArguments arguments, CancellationToken ct)
	{
		(DateTime? start, DateTime? end, bool force) = (arguments.Start, arguments.End, arguments.Force);
		logger.LogWarning("Started rendering all replay minimaps between {start:g} and {end:g}", start, end);

		var posts = await context.Posts
			.Where(p => p.Replay != null && p.CreatedAt >= start && p.CreatedAt <= end)
			.OrderByDescending(p => p.CreatedAt)
			.Select(p => new { PostId = p.Id, ReplayId = p.Replay!.Id })
			.ToArrayAsync(ct);

		logger.LogWarning("Database readout complete. {count} replay minimaps will be rendered.", posts.Length);

		foreach (var post in posts)
		{
			ct.ThrowIfCancellationRequested();
			try
			{
				await minimaps.RenderPostReplayMinimapAsync(post.PostId, force, ct);
			}
			catch (Exception e) when (!ct.IsCancellationRequested)
			{
				logger.LogWarning(e, "Failed to render minimap for replay {replayId} from post {postId}. Skipping.", post.ReplayId, post.PostId);
			}
		}

		logger.LogWarning("Replay Minimaps rendering complete! Processed {count} replay minimaps total.", posts.Length);
	}
}
