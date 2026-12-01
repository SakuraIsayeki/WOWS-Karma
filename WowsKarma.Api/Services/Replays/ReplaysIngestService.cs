using Azure.Storage.Blobs;
using Mapster;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using WowsKarma.Api.Jobs;
using WowsKarma.Api.Data;
using WowsKarma.Api.Data.Models.Replays;
using WowsKarma.Common;
using WowsKarma.Common.Models.DTOs.Replays;

namespace WowsKarma.Api.Services.Replays;

public sealed class ReplaysIngestService
{
	public const string ReplayBlobContainer = "replays";
	public const string SecurityBlobContainer = "rce-replays";
	public const int MaxReplaySize = 5242880;

	private readonly BlobServiceClient _serviceClient;
	private readonly BlobContainerClient _replayContainerClient; // Container for standard replays
	private readonly BlobContainerClient _securityContainerClient; // Container for infected replays
	private readonly ILogger<ReplaysIngestService> _logger;
	private readonly ApiDbContext _context;
	private readonly ReplaysProcessService _processService;
	private readonly BackgroundJobQueue _jobs;

	public ReplaysIngestService(
		ILogger<ReplaysIngestService> logger,
		[FromKeyedServices("replays")] BlobServiceClient serviceClient,
		ApiDbContext context,
		ReplaysProcessService processService,
		BackgroundJobQueue jobs)
	{
		_serviceClient = serviceClient;
		_replayContainerClient = _serviceClient.GetBlobContainerClient(ReplayBlobContainer);
		_securityContainerClient = _serviceClient.GetBlobContainerClient(SecurityBlobContainer);
		_logger = logger;
		_context = context;
		_processService = processService;
		_jobs = jobs;
	}

	/// <summary>
	/// List all replay IDs in the database.
	/// </summary>
	/// <returns>Async enumerable of replay IDs.</returns>
	public IAsyncEnumerable<Guid> ListReplaysAsync() => _listReplaysAsync(_context);
	private static readonly Func<ApiDbContext, IAsyncEnumerable<Guid>> _listReplaysAsync = EF.CompileAsyncQuery(
		(ApiDbContext context) => context.Replays.Select(r => r.Id));

	/// <summary>
	/// Gets a replay by its ID.
	/// </summary>
	/// <param name="id">The replay's ID.</param>
	/// <returns>The replay, or <see langword="null"/> if not found.</returns>
	public Replay? GetReplay(Guid id) => _context.Replays.Find(id);
	
	public async Task<ReplayDTO?> GetReplayDTOAsync(Guid id)
	{
		if (await _context.Replays.FindAsync(id) is not { } replay)
		{
			return null;
		}

		return new()
		{
			Id = replay.Id,
			PostId = replay.PostId,
			ChatMessages = replay.ChatMessages?.Adapt<IEnumerable<ReplayChatMessageDTO>>()
				.Select(m => m with { Username = replay.Players.FirstOrDefault(p => p.AccountId == m.PlayerId).Name }) ?? [],
			Players = replay.Players.Adapt<IEnumerable<ReplayPlayerDTO>>(),
			DownloadUri = $"{_replayContainerClient.Uri}/{replay.BlobName}",
			MinimapUri = replay.MinimapRendered
				? _serviceClient.GetBlobContainerClient(RenderMinimapJob.MinimapBlobContainer).GetBlobClient($"{replay.Id}.mp4").Uri.AbsoluteUri
				: null
		};
	}

	public async Task<Replay> IngestReplayAsync(Guid postId, IFormFile replayFile, CancellationToken ct)
	{
		// Over 5MB is too much for a WOWS Replay file.
		if (replayFile.Length is 0 or > MaxReplaySize)
		{
			throw new ArgumentOutOfRangeException(nameof(replayFile));
		}

		Post post = await _context.Posts.FindAsync([postId], cancellationToken: ct)
			?? throw new ArgumentException("No post was found for specified GUID.", nameof(postId));

		Replay replay = await _processService.ProcessReplayAsync(new Replay(), replayFile.OpenReadStream(), ct);

		// Past here, the replay is valid.

		if (post.ReplayId is { } existingReplayId)
		{
			await RemoveReplayAsync(GetReplay(existingReplayId) ?? throw new InvalidOperationException("Post has a replay ID, but no replay was found."));
		}

		EntityEntry<Replay> entityEntry = _context.Replays.Add(replay with { PostId = postId });
		entityEntry.Entity.BlobName = $"{entityEntry.Entity.Id:N}-{replayFile.FileName}";

		// Set Post reverse nav to replay
		post.ReplayId = entityEntry.Entity.Id;

		await _replayContainerClient.UploadBlobAsync(entityEntry.Entity.BlobName, replayFile.OpenReadStream(), ct);

		await _context.SaveChangesAsync(ct);

		return entityEntry.Entity;
	}
	
	public async Task<Replay> IngestReplayAsync(IFormFile replayFile, CancellationToken ct)
	{
		// Over 5MB is too much for a WOWS Replay file.
		if (replayFile.Length is 0 or > MaxReplaySize)
		{
			throw new ArgumentOutOfRangeException(nameof(replayFile));
		}

		Replay replay = await _processService.ProcessReplayAsync(new Replay(), replayFile.OpenReadStream(), ct);
		EntityEntry<Replay> entityEntry = _context.Replays.Add(replay);
		entityEntry.Entity.BlobName = $"{entityEntry.Entity.Id:N}-{replayFile.FileName}";
		await _replayContainerClient.UploadBlobAsync(entityEntry.Entity.BlobName, replayFile.OpenReadStream(), ct);
		await _context.SaveChangesAsync(ct);

		// Introspect the replay players list and add them to the database.
		uint[] players = replay.Players.Select(p => p.AccountId).ToArray();
		await _jobs.EnqueueAsync<FetchReplayPlayersJob, uint[]>(players, ct);
		
		return replay;
	}

	internal async Task IngestRceFileAsync(IFormFile replayFile)
	{
		string blobName = $"{Guid.NewGuid():N}-{replayFile.FileName}";
		await _securityContainerClient.UploadBlobAsync(blobName, replayFile.OpenReadStream());
		_logger.LogInformation("Ingested RCE file {blobName}. Link: {uri}", blobName, _securityContainerClient.GetBlobClient(blobName).Uri);
	}

	public async Task<Uri> GenerateReplayDownloadLinkAsync(Guid replayId)
	{
		Replay replay = await _context.Replays.FindAsync(replayId) ?? throw new ArgumentException("No replay was found for specified GUID.", nameof(replayId));
		return _replayContainerClient.GetBlobClient(replay.BlobName).Uri;
	}

	public async Task RemoveReplayAsync(Replay replay)
	{
		await _replayContainerClient.DeleteBlobAsync(replay.BlobName);

		_context.Replays.Remove(replay);
		await _context.SaveChangesAsync();
	}
}
