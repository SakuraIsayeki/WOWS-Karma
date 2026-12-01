using System.Security;
using Azure.Storage.Blobs;
using WowsKarma.Api.Infrastructure.Exceptions;
using WowsKarma.Api.Data.Models.Replays;
using WowsKarma.Api.Data;
using WowsKarma.Api.Services.Replays;

namespace WowsKarma.Api.Jobs;

internal sealed class ReprocessReplayJob(ApiDbContext context, ReplaysProcessService processService, [FromKeyedServices("replays")] BlobServiceClient serviceClient, ILogger<ReprocessReplayJob> logger) : QuartzJob<Guid>
{
	protected override async Task ExecuteAsync(Guid replayId, CancellationToken ct)
	{
		Replay replay = await context.Replays.FindAsync(new object[] { replayId }, cancellationToken: ct)
			?? throw new ArgumentException("No replay was found for specified GUID.", nameof(replayId));

		await ReprocessReplayAsync(replay, ct);
		await context.SaveChangesAsync(ct);
	}

	internal async Task<Replay?> ReprocessReplayAsync(Replay replay, CancellationToken ct)
	{
		await using MemoryStream ms = new();
		await serviceClient.GetBlobContainerClient(ReplaysIngestService.ReplayBlobContainer).GetBlobClient(replay.BlobName).DownloadToAsync(ms, ct);
		ms.Position = 0;

		try
		{
			return await processService.ProcessReplayAsync(replay, ms, ct);
		}
		// Catch any CVE-2022-31265 related exceptions and log them.
		catch (InvalidReplayException e) when (e.InnerException is SecurityException se && se.Data["exploit"] is "CVE-2022-31265")
		{
			logger.LogWarning("CVE-2022-31265 exploit detected in replay {replayId}. Please delete both post and replay from the platform at once.", replay.Id);
		}
		catch (Exception e)
		{
			logger.LogWarning(e, "Failed to reprocess replay {replayId}.", replay.Id);
		}

		return null;
	}
}
