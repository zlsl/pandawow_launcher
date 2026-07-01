using System.Buffers;
using System.Security.Cryptography;

namespace PandaWOW.Launcher.Updates;

public sealed class FileHashService
{
    private const int BufferSize = 1024 * 1024;

    public async Task<string> ComputeMd5Async(
        string path,
        long byteLimit = 0,
        CancellationToken cancellationToken = default)
    {
        await using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            BufferSize,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        using var md5 = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
        var buffer = ArrayPool<byte>.Shared.Rent(BufferSize);

        try
        {
            var remaining = byteLimit > 0
                ? Math.Min(byteLimit, stream.Length)
                : stream.Length;
            while (remaining > 0)
            {
                var requested = (int)Math.Min(buffer.Length, remaining);
                var count = await stream.ReadAsync(
                    buffer.AsMemory(0, requested),
                    cancellationToken);
                if (count == 0)
                {
                    break;
                }

                md5.AppendData(buffer, 0, count);
                remaining -= count;
            }

            return Convert.ToHexString(md5.GetHashAndReset());
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }
}
