using DSharpPlus.Entities;
using WowsKarma.Api.Utilities;
using WowsKarma.Api.Services.Discord;

namespace WowsKarma.Api.Jobs;

internal sealed class LogPostDeletionJob(PostWebhookService webhooks) : QuartzJob<PlayerPostDTO>
{
	protected override async Task ExecuteAsync(PlayerPostDTO post, CancellationToken ct)
	{
		// Send the webhook.
		DiscordEmbedBuilder embed = new()
		{
			Author = new() { Name = post.Author.Username, Url = post.Author.GetPlayerProfileLink() },
			Title = $"**Deleted Post on {post.Player.Username} :** \"{post.Title}\".",
			Url = post.GetPostLink(),
			Color = DiscordColor.Red
		};

		embed.AddField("Post ID", post.Id.ToString());

		await webhooks.SendAsync(embed);
	}
}
