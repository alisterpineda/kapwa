namespace Kapwa.Core.Media;

// A file streamed into storage: its SHA-256 (lowercase hex), its length and its first bytes (up to 16).
public sealed record StoredFile(string Sha256, long ByteSize, byte[] Head);
