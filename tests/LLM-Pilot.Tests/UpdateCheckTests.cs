using System;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using LLM_Pilot.Core.Updates;
using Xunit;

namespace LLM_Pilot.Tests;

public class UpdateCheckTests
{
    private sealed class Answer(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public HttpRequestMessage? Request;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Request = request;
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
        }
    }

    [Theory]
    [InlineData("1.4.0", "1.3.0.0", true)]
    [InlineData("1.10.0", "1.9.9.0", true)]
    [InlineData("1.3.0", "1.3.0.0", false)]
    [InlineData("1.3", "1.3.0.0", false)]
    [InlineData("1.2.0", "1.3.0.0", false)] // a build that is not published yet
    public void Only_a_higher_version_counts_as_new(string latest, string installed, bool expected)
        => Assert.Equal(expected, UpdateCheck.IsNewer(Version.Parse(latest), Version.Parse(installed)));

    [Theory]
    [InlineData("v1.3.0", "1.3.0")]
    [InlineData("1.3.0", "1.3.0")]
    [InlineData("v1.4.0-beta", null)]
    [InlineData("nightly", null)]
    [InlineData(null, null)]
    public void Release_names_are_read_as_versions(string? tag, string? expected)
        => Assert.Equal(expected, UpdateCheck.Parse(tag)?.ToString());

    [Fact]
    public async Task The_newest_release_is_read_from_GitHub()
    {
        var answer = new Answer(HttpStatusCode.OK, """{"tag_name":"v1.4.0","html_url":"https://example.com"}""");
        Assert.Equal(new Version(1, 4, 0), await UpdateCheck.GetLatestAsync(answer));
        Assert.Equal(UpdateCheck.LatestReleaseApi, answer.Request!.RequestUri!.ToString());
        Assert.Equal("LLM-Pilot", answer.Request.Headers.UserAgent.ToString());
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, "rate limit")]
    [InlineData(HttpStatusCode.OK, "<html>login</html>")]
    [InlineData(HttpStatusCode.OK, "[]")]
    [InlineData(HttpStatusCode.OK, """{"tag_name":5}""")]
    public async Task An_unusable_answer_is_no_new_version(HttpStatusCode status, string body)
        => Assert.Null(await UpdateCheck.GetLatestAsync(new Answer(status, body)));
}
