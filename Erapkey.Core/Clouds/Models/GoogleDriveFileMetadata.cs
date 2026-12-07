namespace Erapkey.Core.Clouds.Models
{
    /// <summary>Metadata part of a multipart upload: only the file name.</summary>
    internal sealed record GoogleDriveFileMetadata(string Name);
}
