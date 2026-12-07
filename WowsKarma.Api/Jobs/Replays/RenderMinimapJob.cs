using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Microsoft.EntityFrameworkCore;
using WowsKarma.Api.Data;
using WowsKarma.Api.Data.Models.Replays;
using WowsKarma.Api.Minimap.Client;
using WowsKarma.Api.Services.Replays;
using WowsKarma.Common;

namespace WowsKarma.Api.Jobs;

/// <summary>
/// Provides minimap rendering for existing post replays.
/// </summary>
public sealed class RenderMinimapJob : QuartzJob<RenderMinimapArguments>
{
	protected override Task ExecuteAsync(RenderMinimapArguments arguments, CancellationToken ct)
		=> RenderPostReplayMinimapAsync(arguments.PostId, arguments.Force, ct);

	public const string MinimapBlobContainer = "minimaps";

	private readonly MinimapApiClient _client;
	private readonly BlobContainerClient _replayContainerClient;
	private readonly ApiDbContext _context;
	private readonly ILogger<RenderMinimapJob> _logger;
	private readonly BlobContainerClient _containerClient;

	public RenderMinimapJob(
		MinimapApiClient client,
		ApiDbContext context,
		ILogger<RenderMinimapJob> logger,
		[FromKeyedServices("replays")] BlobServiceClient serviceClient
	) {
		_client = client;
		_replayContainerClient = serviceClient.GetBlobContainerClient(ReplaysIngestService.ReplayBlobContainer);
		_context = context;
		_logger = logger;

		_containerClient = serviceClient.GetBlobContainerClient(MinimapBlobContainer);

		if (!_containerClient.Exists())
		{
			_containerClient.Create(PublicAccessType.Blob);
		}
	}

	/// <summary>
	/// Renders the minimap for the specified post's replay.
	/// </summary>
	/// <param name="postId">The ID of the post to render the minimap for.</param>
	/// <param name="force">Whether to force rendering the minimap, even if it has already been rendered.</param>
	/// <param name="ct">The cancellation token.</param>
	public async Task RenderPostReplayMinimapAsync(Guid postId, bool force = false, CancellationToken ct = default)
	{
		_logger.LogDebug("Rendering minimap for post {postId}.", postId);

		using Post post = await _context.Posts.Include(static r => r.Replay).FirstOrDefaultAsync(p => p.Id == postId, cancellationToken: ct)
			?? throw new ArgumentException($"Post with ID {postId} does not exist.", nameof(postId));

		if (!force && post.Replay is null or { MinimapRendered: true })
		{
			_logger.LogInformation("Skipping minimap rendering for post {postId}.", postId);
            return;
		}

		await using MemoryStream ms = await FetchReplayFileAsync(post.Replay.Id, ct);
		ms.Position = 0;

		_logger.LogDebug("Rendering minimap for replay {replayId} from post {postId}. Target player ID: {targetPlayerId}", post.Replay.Id, postId, post.PlayerId);
		byte[] response = await _client.RenderReplayMinimapAsync(ms.ToArray(), post.Replay.Id.ToString(), post.PlayerId, ct);

        _logger.LogInformation("Minimap rendered for replay {replayId} from post {postId}.", post.Replay.Id, postId);
		await UploadReplayMinimapAsync(post.Replay.Id, response, force, ct);

		post.Replay.MinimapRendered = true;
		await _context.SaveChangesAsync(ct);
	}

	/// <summary>
	/// Uploads the rendered minimap for the specified post's replay to Azure storage.
	/// </summary>
	/// <param name="replayId">The ID of the replay to upload the minimap for.</param>
	/// <param name="content">The minimap video as a blob.</param>
	/// <param name="force">Whether to force uploading the minimap, even if it has already been uploaded.</param>
	/// <param name="ct">The cancellation token.</param>
	/// <exception cref="ArgumentException">Thrown when no post was found.</exception>
	private async ValueTask UploadReplayMinimapAsync(Guid replayId, byte[] content, bool force, CancellationToken ct = default)
	{
		_logger.LogDebug("Uploading minimap for replay {replayId} to Azure storage.", replayId);

		using Post post = await _context.Posts.Include(static r => r.Replay).FirstOrDefaultAsync(p => p.Replay.Id == replayId, ct)
			?? throw new ArgumentException($"Post with replay ID {replayId} does not exist.", nameof(replayId));

		if (!force && post.Replay is null or { MinimapRendered: true })
		{
			_logger.LogInformation("Skipping minimap upload for replay {replayId}.", replayId);
			return;
		}

		await using MemoryStream ms = new(content);
		ms.Position = 0;


		await _containerClient.GetBlobClient($"{post.Replay.Id}.mp4").UploadAsync(ms, overwrite: true, cancellationToken: ct);
		_logger.LogInformation("Minimap uploaded for replay {replayId} to Azure storage.", replayId);
	}


	private async Task<MemoryStream> FetchReplayFileAsync(Guid replayId, CancellationToken ct)
	{
		Replay replay = await _context.Replays.FindAsync(new object[] { replayId }, cancellationToken: ct)
			?? throw new ArgumentException("No replay was found for specified GUID.", nameof(replayId));

		BlobClient blobClient = _replayContainerClient.GetBlobClient(replay.BlobName);

		MemoryStream ms = new();
		await blobClient.DownloadToAsync(ms, ct);
		ms.Position = 0;

		return ms;
	}
}
