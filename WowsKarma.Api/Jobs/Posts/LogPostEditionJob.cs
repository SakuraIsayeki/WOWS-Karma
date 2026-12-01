using DSharpPlus.Entities;
using WowsKarma.Api.Utilities;
using Mapster;
using WowsKarma.Api.Data;
using WowsKarma.Api.Services.Discord;
using WowsKarma.Api.Services.Posts;

namespace WowsKarma.Api.Jobs;

internal sealed class LogPostEditionJob(ApiDbContext dbContext, PostWebhookService webhooks) : QuartzJob<Guid>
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
			Title = $"**Edited Post on {postDto.Player.Username} :** \"{postDto.Title}\".",
			Url = postDto.GetPostLink(),
			Color = new(0xffc400) // Dark Yellow
		};

		PostWebhookService.AddPostContent(embed, postDto);

		await webhooks.SendAsync(embed);
	}
}
