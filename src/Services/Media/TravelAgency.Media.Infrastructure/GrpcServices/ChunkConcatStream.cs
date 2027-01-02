using Grpc.Core;
using TravelAgency.Contracts.Grpc.Media;

namespace TravelAgency.Media.Infrastructure.GrpcServices;

/// <summary>Читает байты hotel-image из потока gRPC кусками, без сборки всего файла в памяти.</summary>
internal sealed class ChunkConcatStream : Stream
{
    private readonly IAsyncStreamReader<UploadHotelImageRequest> _reader;
    private readonly CancellationToken _cancellationToken;
    private byte[] _current;
    private int _offset;
    private bool _completed;

    /// <summary>Сколько байт уже отдано читателю, включая кусок из первого сообщения.</summary>
    public long BytesRead { get; private set; }

    public ChunkConcatStream(
        IAsyncStreamReader<UploadHotelImageRequest> reader,
        CancellationToken cancellationToken,
        Google.Protobuf.ByteString? firstChunk = null)
    {
        _reader = reader;
        _cancellationToken = cancellationToken;
        _current = firstChunk is null || firstChunk.IsEmpty ? [] : firstChunk.ToByteArray();
    }

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override void Flush()
    {
    }

    public override int Read(byte[] buffer, int offset, int count) =>
        ReadAsync(buffer.AsMemory(offset, count), _cancellationToken).AsTask().GetAwaiter().GetResult();

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
    {
        if (buffer.Length == 0)
            return 0;

        while (_offset >= _current.Length)
        {
            if (_completed)
                return 0;
            if (!await _reader.MoveNext(ct == default ? _cancellationToken : ct))
            {
                _completed = true;
                return 0;
            }

            _current = _reader.Current.Chunk.ToByteArray();
            _offset = 0;
        }

        var take = Math.Min(buffer.Length, _current.Length - _offset);
        _current.AsMemory(_offset, take).CopyTo(buffer);
        _offset += take;
        BytesRead += take;
        return take;
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
