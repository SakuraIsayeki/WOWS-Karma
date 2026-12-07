using Microsoft.AspNetCore.SignalR;
using WowsKarma.Api.Hubs;
using WowsKarma.Common.Hubs;

namespace WowsKarma.Api.Jobs;

internal sealed class BroadcastPostDeletionJob(IHubContext<PostHub, IPostHubPush> hubContext) : QuartzJob<Guid>
{
	protected override async Task ExecuteAsync(Guid postId, CancellationToken ct)
	{
		// Send the update to the clients.
		await hubContext.Clients.All.DeletedPost(postId);
	}
}
