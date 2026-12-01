using WowsKarma.Api.Data.Models.Notifications;
using WowsKarma.Api.Data;
using WowsKarma.Api.Services.Posts;
using WowsKarma.Api.Services;

namespace WowsKarma.Api.Jobs;

internal sealed class NotifyPostEditionJob(ApiDbContext dbContext, NotificationService notifications) : QuartzJob<Guid>
{
	protected override async Task ExecuteAsync(Guid postId, CancellationToken ct)
	{
		// Get the post from the database, and adapt to DTO.
		using Post post = PostService.GetPost(dbContext, postId) ?? throw new InvalidOperationException($"Post {postId} not found.");

		// Send the notification.
		await notifications.SendNewNotification(new PostEditedNotification
		{
			AccountId = post.Player.Id,
			PostId = post.Id
		});
	}
}
