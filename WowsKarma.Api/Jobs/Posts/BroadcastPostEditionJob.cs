using Mapster;
using Microsoft.AspNetCore.SignalR;
using WowsKarma.Api.Data;
using WowsKarma.Api.Hubs;
using WowsKarma.Api.Services.Posts;
using WowsKarma.Common.Hubs;

namespace WowsKarma.Api.Jobs;

internal sealed class BroadcastPostEditionJob(ApiDbContext dbContext, IHubContext<PostHub, IPostHubPush> hubContext) : QuartzJob<Guid>
{
	protected override async Task ExecuteAsync(Guid postId, CancellationToken ct)
	{
		// Get the post from the database, and adapt to DTO.
		using Post post = PostService.GetPost(dbContext, postId) ?? throw new InvalidOperationException($"Post {postId} not found.");
		PlayerPostDTO postDto = post.Adapt<PlayerPostDTO>();

		// Send the update to the clients.
		await hubContext.Clients.All.EditedPost(postDto);
	}
}
