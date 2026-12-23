using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>A liked track's own page: found on YouTube's results, read from the island's player.</summary>
public class TrackLinksTests
{
    [Fact]
    public void The_first_result_not_the_advert()
    {
        var html = "...{\"adSlotRenderer\":{\"videoId\":\"AAAAAAAAAAA\"}}...{\"videoRenderer\":{\"videoId\":\"dQw4w9WgXcQ\",\"thumbnail\":...}}...{\"videoRenderer\":{\"videoId\":\"zzzzzzzzzzz\"";
        Assert.Equal("dQw4w9WgXcQ", TrackLinks.FirstVideoId(html));
        Assert.Null(TrackLinks.FirstVideoId("<html>no results</html>"));
    }

    [Theory]
    [InlineData("https://music.youtube.com/watch?v=dQw4w9WgXcQ&list=RDAMVM", "https://music.youtube.com/watch?v=dQw4w9WgXcQ")]
    [InlineData("https://www.youtube.com/watch?feature=x&v=dQw4w9WgXcQ&t=30", "https://www.youtube.com/watch?v=dQw4w9WgXcQ")]
    [InlineData("https://open.spotify.com/track/4uLU6hMCjMI75M1A2tKUQC?si=abc", "https://open.spotify.com/track/4uLU6hMCjMI75M1A2tKUQC")]
    [InlineData("https://www.deezer.com/en/track/3135556", "https://www.deezer.com/en/track/3135556")]
    [InlineData("https://music.apple.com/us/album/x/1440?i=1440857781", "https://music.apple.com/us/album/x/1440?i=1440857781")]
    public void A_track_page_is_kept_to_the_track(string url, string page) => Assert.Equal(page, TrackLinks.TrackPage(url));

    [Theory]
    [InlineData("https://music.youtube.com/")]
    [InlineData("https://music.youtube.com/search?q=muse")]
    [InlineData("https://open.spotify.com/collection/playlists")]
    [InlineData("http://www.youtube.com/watch?v=dQw4w9WgXcQ")]
    [InlineData(null)]
    public void A_page_that_is_not_one_track_is_not_kept(string? url) => Assert.Null(TrackLinks.TrackPage(url));

    [Fact]
    public void Only_services_that_let_anyone_look_up_a_track()
    {
        Assert.True(TrackLinks.CanFind("YouTube Music"));
        Assert.True(TrackLinks.CanFind("Deezer"));
        Assert.False(TrackLinks.CanFind("Spotify"));
        Assert.False(TrackLinks.CanFind("Яндекс Музыка"));
        Assert.False(TrackLinks.CanFind(null));
    }
}
