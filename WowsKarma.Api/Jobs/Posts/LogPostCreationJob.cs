using WowsKarma.Common.Models.DTOs.Replays;
using DSharpPlus.Entities;
using WowsKarma.Api.Utilities;
using Mapster;
using WowsKarma.Api.Data;
using WowsKarma.Api.Services.Discord;
using WowsKarma.Api.Services.Posts;

namespace WowsKarma.Api.Jobs;

internal sealed class LogPostCreationJob(ApiDbContext dbContext, PostWebhookService webhooks) : QuartzJob<Guid>
{
	protected override async Task ExecuteAsync(Guid postId, CancellationToken ct)
	{
		// Get the post from the database, and adapt to DTO.
		using Post post = PostService.GetPost(dbContext, postId) ?? throw new InvalidOperationException($"Post {postId} not found.");
		PlayerPostDTO postDto = post.Adapt<PlayerPostDTO>();

		// Send the webhook.
		DiscordEmbedBuilder embed = new()
		{
			Author = new() { Name = postDto.Author.Username, Url = postDto.Author.GetPlayerProfileLink() },
			Title = $"**New Post on {postDto.Player.Username} :** \"{postDto.Title}\".",
			Url = postDto.GetPostLink(),
			Color = DiscordColor.Green
		};

		AddReplayStatus(embed, postDto.Replay);
		PostWebhookService.AddPostContent(embed, postDto);

		await webhooks.SendAsync(embed);
	}

	private static DiscordEmbedBuilder AddReplayStatus(DiscordEmbedBuilder embed, ReplayDTO? replay) => embed.AddField("Replay", replay is null
		? "*No replay provided*"
		: $"[{replay.Id}]({replay.DownloadUri})"
	);
}
