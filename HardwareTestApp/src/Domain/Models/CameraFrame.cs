namespace FCT.G6T.Domain.Models;

public sealed class CameraFrame
{
    // Owned by the frame producer and never reused or modified after publication.
    public required byte[] Bgr24Data { get; init; }
    public required int Width { get; init; }
    public required int Height { get; init; }
    public required int Stride { get; init; }
    public DateTime Timestamp { get; init; }

    public bool HasValidBgr24Data => Width > 0 && Height > 0 && Stride >= (long)Width * 3 &&
        Bgr24Data.LongLength >= (long)Stride * Height;
}
