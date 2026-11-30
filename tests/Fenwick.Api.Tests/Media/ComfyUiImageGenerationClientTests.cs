using System.Net;
using Fenwick.Api.Media;
using Microsoft.Extensions.Options;

namespace Fenwick.Api.Tests.Media;

public class ComfyUiImageGenerationClientTests
{
    /// <summary>Stands in for ComfyUI: answers /prompt, /history/{id}, and /view with canned data.</summary>
    private sealed class FakeComfyHandler : HttpMessageHandler
    {
        public int HistoryReadyOnCall { get; init; } = 1;
        public bool PromptSucceeds { get; init; } = true;
        public int HistoryCalls { get; private set; }

        private static readonly byte[] PngBytes = [0x89, 0x50, 0x4E, 0x47];

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;

            if (path.EndsWith("/prompt"))
            {
                return Task.FromResult(PromptSucceeds
                    ? Json(HttpStatusCode.OK, "{\"prompt_id\":\"p1\"}")
                    : Json(HttpStatusCode.BadRequest, "{\"error\":\"bad node\"}"));
            }

            if (path.Contains("/history/"))
            {
                HistoryCalls++;
                return Task.FromResult(HistoryCalls >= HistoryReadyOnCall
                    ? Json(HttpStatusCode.OK,
                        "{\"p1\":{\"outputs\":{\"9\":{\"images\":[{\"filename\":\"fenwick_0001.png\",\"subfolder\":\"\",\"type\":\"output\"}]}}}}")
                    : Json(HttpStatusCode.OK, "{}")); // still running: promptId not present yet
            }

            if (path.EndsWith("/view"))
            {
                var ok = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(PngBytes) };
                ok.Content.Headers.ContentType = new("image/png");
                return Task.FromResult(ok);
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        private static HttpResponseMessage Json(HttpStatusCode code, string body)
        {
            var message = new HttpResponseMessage(code) { Content = new StringContent(body) };
            message.Content.Headers.ContentType = new("application/json");
            return message;
        }
    }

    private static ComfyUiImageGenerationClient Client(FakeComfyHandler handler, ImageGenerationOptions? options = null)
    {
        var http = new HttpClient(handler) { BaseAddress = new Uri("http://localhost:8188/") };
        var opts = options ?? new ImageGenerationOptions { PollIntervalMs = 1, TimeoutSeconds = 10 };
        return new ComfyUiImageGenerationClient(http, Options.Create(opts), new ComfyWorkflowBuilder());
    }

    private static ImagePrompt BasePrompt() =>
        new(Guid.NewGuid(), "a kindly clerk", "child, nsfw", RenderPipeline.BaseModel, null, null);

    [Fact]
    public async Task Generate_SubmitsPollsAndReturnsTheImageBytes()
    {
        var image = await Client(new FakeComfyHandler()).GenerateAsync(BasePrompt());

        Assert.NotEmpty(image.Bytes);
        Assert.Equal("image/png", image.MediaType);
        Assert.Contains("p1", image.SourceReference);
        Assert.Contains("fenwick_0001.png", image.SourceReference);
    }

    [Fact]
    public async Task Generate_PollsHistoryUntilTheJobIsReady()
    {
        var handler = new FakeComfyHandler { HistoryReadyOnCall = 3 };

        await Client(handler).GenerateAsync(BasePrompt());

        Assert.Equal(3, handler.HistoryCalls);
    }

    [Fact]
    public async Task Generate_WhenComfyRejectsTheWorkflow_Throws()
    {
        var handler = new FakeComfyHandler { PromptSucceeds = false };

        await Assert.ThrowsAsync<ImageGenerationException>(() => Client(handler).GenerateAsync(BasePrompt()));
    }

    [Fact]
    public async Task Generate_WhenTheJobNeverCompletes_TimesOut()
    {
        var handler = new FakeComfyHandler { HistoryReadyOnCall = int.MaxValue };
        var client = Client(handler, new ImageGenerationOptions { PollIntervalMs = 1, TimeoutSeconds = 0 });

        await Assert.ThrowsAsync<ImageGenerationException>(() => client.GenerateAsync(BasePrompt()));
    }

    [Fact]
    public async Task Generate_ReferencePipeline_IsNotSupported()
    {
        var prompt = new ImagePrompt(Guid.NewGuid(), "pos", "neg", RenderPipeline.Reference, null, "seed.png");

        await Assert.ThrowsAsync<NotSupportedException>(() => Client(new FakeComfyHandler()).GenerateAsync(prompt));
    }
}
