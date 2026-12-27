using System.IO.Compression;
using System.Text;

namespace PrivateServer.State;

/// <summary>
/// Shared bounded-I/O and atomic-file helpers used across sync, proxy, and episode endpoints.
/// </summary>
public static class IoHelpers
{
    public static bool TryDecompressGzip(byte[] raw, int maxBytes, out byte[] payload)
    {
        payload = Array.Empty<byte>();
        if (raw.Length < 2 || raw[0] != 0x1F || raw[1] != 0x8B || maxBytes <= 0)
        {
            return false;
        }

        try
        {
            using var input = new MemoryStream(raw);
            using var gzip = new GZipStream(input, CompressionMode.Decompress);
            using var output = new MemoryStream();
            byte[] buffer = new byte[16 * 1024];
            int total = 0;
            int read;
            while ((read = gzip.Read(buffer, 0, buffer.Length)) > 0)
            {
                total += read;
                if (total > maxBytes)
                {
                    return false;
                }

                output.Write(buffer, 0, read);
            }

            payload = output.ToArray();
            return true;
        }
        catch (InvalidDataException)
        {
            return false;
        }
    }

    public static async Task<byte[]?> ReadStreamBoundedAsync(
        Stream stream,
        int maxBytes,
        CancellationToken ct)
    {
        using var output = new MemoryStream();
        byte[] buffer = new byte[16 * 1024];
        int total = 0;
        int read;
        while ((read = await stream.ReadAsync(buffer, ct)) > 0)
        {
            total += read;
            if (total > maxBytes)
            {
                return null;
            }

            output.Write(buffer, 0, read);
        }

        return output.ToArray();
    }

    public static void WriteFileAtomic(string destPath, byte[] bytes, bool overwrite = true)
    {
        string? dir = Path.GetDirectoryName(destPath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        string tmpPath = destPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(tmpPath, bytes);
            File.Move(tmpPath, destPath, overwrite: overwrite);
        }
        catch
        {
            TryDeleteQuietly(tmpPath);
            throw;
        }
    }

    public static async Task WriteFileAtomicAsync(
        string destPath,
        byte[] bytes,
        CancellationToken ct,
        bool overwrite = true)
    {
        string? dir = Path.GetDirectoryName(destPath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        string tmpPath = destPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllBytesAsync(tmpPath, bytes, ct);
            File.Move(tmpPath, destPath, overwrite: overwrite);
        }
        catch
        {
            TryDeleteQuietly(tmpPath);
            throw;
        }
    }

    public static void WriteTextAtomic(string destPath, string text, bool overwrite = true) =>
        WriteFileAtomic(destPath, Encoding.UTF8.GetBytes(text), overwrite);

    public static Task WriteTextAtomicAsync(
        string destPath,
        string text,
        CancellationToken ct,
        bool overwrite = true) =>
        WriteFileAtomicAsync(destPath, Encoding.UTF8.GetBytes(text), ct, overwrite);

    private static void TryDeleteQuietly(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
