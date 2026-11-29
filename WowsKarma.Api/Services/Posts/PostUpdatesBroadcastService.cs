using Mapster;
using Microsoft.AspNetCore.SignalR;
using WowsKarma.Api.Data;
using WowsKarma.Api.Data.Models.Notifications;
using WowsKarma.Api.Hubs;
using WowsKarma.Api.Services.Discord;
using WowsKarma.Common.Hubs;


namespace WowsKarma.Api.Services.Posts;

/// <summary>
/// Broadcasts post changes to SignalR hubs and Discord webhooks.
/// </summary>
public sealed class PostUpdatesBroadcastService
{
	private readonly ApiDbContext _dbContext;
	private readonly IHubContext<PostHub, IPostHubPush> _hubContext;
	private readonly NotificationService _notificationService;
	private readonly PostWebhookService _webhookService;

	public PostUpdatesBroadcastService(ApiDbContext dbContext, IHubContext<PostHub, IPostHubPush> hubContext, 
		NotificationService notificationService, PostWebhookService webhookService)
	{
		_dbContext = dbContext;
		_hubContext = hubContext;
		_notificationService = notificationService;
		_webhookService = webhookService;
	}

	#region Creation
	
	public async Task LogPostCreationAsync(Guid postId)
	{
		// Get the post from the database, and adapt to DTO.
		using Post post = PostService.GetPost(_dbContext, postId) ?? throw new InvalidOperationException($"Post {postId} not found.");
		PlayerPostDTO postDto = post.Adapt<PlayerPostDTO>();
		
		// Send the webhook.
		await _webhookService.SendNewPostWebhookAsync(postDto);
	}
	
	public async Task BroadcastPostCreationAsync(Guid postId)
	{
		// Get the post from the database, and adapt to DTO.
		using Post post = PostService.GetPost(_dbContext, postId) ?? throw new InvalidOperationException($"Post {postId} not found.");
		PlayerPostDTO postDto = post.Adapt<PlayerPostDTO>();
		
		// Send the update to the clients.
		await _hubContext.Clients.All.NewPost(postDto);
	}
	
	public async Task NotifyPostCreationAsync(Guid postId)
	{
		// Get the post from the database, and adapt to DTO.
		using Post post = PostService.GetPost(_dbContext, postId) ?? throw new InvalidOperationException($"Post {postId} not found.");

		// Send the notification.
		await _notificationService.SendNewNotification(new PostAddedNotification
		{
			AccountId = post.Player.Id,
			PostId = post.Id
		});
	}
	
	#endregion

	#region Edition

	public async Task LogPostEditionAsync(Guid postId)
	{
		// Get the post from the database, and adapt to DTO.
		using Post post = PostService.GetPost(_dbContext, postId) ?? throw new InvalidOperationException($"Post {postId} not found.");
		PlayerPostDTO postDto = post.Adapt<PlayerPostDTO>();
		
		// Send the webhook.
		await _webhookService.SendEditedPostWebhookAsync(postDto);
	}

	public async Task BroadcastPostEditionAsync(Guid postId)
	{
		// Get the post from the database, and adapt to DTO.
		using Post post = PostService.GetPost(_dbContext, postId) ?? throw new InvalidOperationException($"Post {postId} not found.");
		PlayerPostDTO postDto = post.Adapt<PlayerPostDTO>();
		
		// Send the update to the clients.
		await _hubContext.Clients.All.EditedPost(postDto);
	}
	
	public async Task NotifyPostEditionAsync(Guid postId)
	{
		// Get the post from the database, and adapt to DTO.
		using Post post = PostService.GetPost(_dbContext, postId) ?? throw new InvalidOperationException($"Post {postId} not found.");

		// Send the notification.
		await _notificationService.SendNewNotification(new PostEditedNotification
		{
			AccountId = post.Player.Id,
			PostId = post.Id
		});
	}

	#endregion
	
	#region Deletion
	
	public async Task LogPostDeletionAsync(PlayerPostDTO post)
	{
		// Send the webhook.
		await _webhookService.SendDeletedPostWebhookAsync(post);
	}

	public async Task BroadcastPostDeletionAsync(Guid postId)
	{
		// Send the update to the clients.
		await _hubContext.Clients.All.DeletedPost(postId);
	}

	#endregion
}
