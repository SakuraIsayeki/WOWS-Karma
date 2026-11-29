using WowsKarma.Api.Services.Posts;

namespace WowsKarma.Api.Jobs;

internal sealed class LogPostCreationJob(PostUpdatesBroadcastService posts) : QuartzJob<Guid>
{
	protected override Task ExecuteAsync(Guid postId, CancellationToken ct) => posts.LogPostCreationAsync(postId);
}

internal sealed class BroadcastPostCreationJob(PostUpdatesBroadcastService posts) : QuartzJob<Guid>
{
	protected override Task ExecuteAsync(Guid postId, CancellationToken ct) => posts.BroadcastPostCreationAsync(postId);
}

internal sealed class NotifyPostCreationJob(PostUpdatesBroadcastService posts) : QuartzJob<Guid>
{
	protected override Task ExecuteAsync(Guid postId, CancellationToken ct) => posts.NotifyPostCreationAsync(postId);
}

internal sealed class LogPostEditionJob(PostUpdatesBroadcastService posts) : QuartzJob<Guid>
{
	protected override Task ExecuteAsync(Guid postId, CancellationToken ct) => posts.LogPostEditionAsync(postId);
}

internal sealed class BroadcastPostEditionJob(PostUpdatesBroadcastService posts) : QuartzJob<Guid>
{
	protected override Task ExecuteAsync(Guid postId, CancellationToken ct) => posts.BroadcastPostEditionAsync(postId);
}

internal sealed class NotifyPostEditionJob(PostUpdatesBroadcastService posts) : QuartzJob<Guid>
{
	protected override Task ExecuteAsync(Guid postId, CancellationToken ct) => posts.NotifyPostEditionAsync(postId);
}

internal sealed class LogPostDeletionJob(PostUpdatesBroadcastService posts) : QuartzJob<PlayerPostDTO>
{
	protected override Task ExecuteAsync(PlayerPostDTO post, CancellationToken ct) => posts.LogPostDeletionAsync(post);
}

internal sealed class BroadcastPostDeletionJob(PostUpdatesBroadcastService posts) : QuartzJob<Guid>
{
	protected override Task ExecuteAsync(Guid postId, CancellationToken ct) => posts.BroadcastPostDeletionAsync(postId);
}
