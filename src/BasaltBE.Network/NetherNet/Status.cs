namespace BasaltBE.Network.NetherNet;

internal enum Status {
    Ok = 0,
    InvalidArgument = -1,
    OutOfMemory = -2,
    PeerNotFound = -3,
    ChannelNotOpen = -4,
    BufferTooSmall = -5,
    InvalidOffer = -6,
    Failed = -7,
    SendQueueFull = -8
}
