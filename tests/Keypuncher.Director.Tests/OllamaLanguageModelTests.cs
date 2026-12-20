using System.Net;
using System.Text.Json;
using Keypuncher.Inference.Ollama;

namespace Keypuncher.Director.Tests;

public class OllamaLanguageModelTests
{
    /// <summary>A body whose reads never end and take no notice of being cancelled, like Android's handler waiting on a
    /// connection whose answer was lost on Wi-Fi (2026-12-20).</summary>
    private sealed class DeafStream : Stream
    {
        private readonly TaskCompletionSource<int> _never = new();
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => 0; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => _never.Task.GetAwaiter().GetResult();
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => _never.Task;
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => new(_never.Task);
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class HungOllama : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new DeafStream()) });
    }

    [Fact]
    public async Task A_call_whose_answer_never_arrives_is_let_go_even_when_the_read_ignores_its_cancellation()
    {
        var model = new OllamaLanguageModel(new HttpClient(new HungOllama()) { BaseAddress = new Uri("http://192.168.0.6:11434/") }, "qwen3:4b", role: "author")
        {
            CallLimit = TimeSpan.FromMilliseconds(200),
            HardLimitGrace = TimeSpan.FromMilliseconds(200),
        };
        using var schema = JsonDocument.Parse("""{"type":"object"}""");
        var call = model.GenerateJsonAsync("system", "prompt", schema.RootElement);
        var first = await Task.WhenAny(call, Task.Delay(TimeSpan.FromSeconds(10)));
        Assert.Same(call, first);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call);
    }

    [Fact]
    public void Every_client_for_Ollama_connects_quickly_and_drops_idle_connections()
    {
        using var handler = OllamaHttp.Handler();
        Assert.Equal(OllamaHttp.ConnectTimeout, handler.ConnectTimeout);
        Assert.NotNull(handler.ConnectCallback);
        Assert.True(handler.PooledConnectionIdleTimeout <= TimeSpan.FromMinutes(1));
    }
}
