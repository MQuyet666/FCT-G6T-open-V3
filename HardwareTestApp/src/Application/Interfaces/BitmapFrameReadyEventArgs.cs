namespace FCT.G6T.Application.Interfaces;

public sealed class BitmapFrameReadyEventArgs : EventArgs
{
    // Valid during event delivery. Subscribers retaining the image must clone it.
    public required Bitmap Frame { get; init; }
    public DateTime Timestamp { get; init; }
}
