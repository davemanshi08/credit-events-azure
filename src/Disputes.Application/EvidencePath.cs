namespace Disputes.Application;

/// <summary>Evidence blobs live at evidence/{disputeId}/{fileName}.</summary>
public static class EvidencePath
{
    public static bool TryGetDisputeId(string blobUrl, out Guid disputeId)
    {
        disputeId = Guid.Empty;
        if (!Uri.TryCreate(blobUrl, UriKind.Absolute, out var uri)) return false;
        var parts = uri.AbsolutePath.Trim('/').Split('/');
        return parts.Length >= 3 && parts[0] == "evidence" && Guid.TryParse(parts[1], out disputeId);
    }
}
