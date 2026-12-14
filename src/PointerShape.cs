// One byte in each preview frame. A stock pointer can be rendered by Windows
// locally, without making each movement wait for another frame.
internal enum PointerShape : byte
{
    Arrow, Text, Wait, Cross, Up, DiagonalNW, DiagonalNE,
    Horizontal, Vertical, Move, No, Hand, Busy, Help
}
