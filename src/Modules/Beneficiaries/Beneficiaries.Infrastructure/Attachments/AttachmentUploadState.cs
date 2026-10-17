using BuildingBlocks.Web.Files;

namespace Beneficiaries.Infrastructure.Attachments;

/// <summary>
/// BS-A8 (review L-A): the upload handler's temp file, handed to the endpoint (one per request scope). The handler only
/// writes the temp file and saves the row; the endpoint moves the file into place once the command's transaction has
/// committed, and deletes the temp file when the command failed - the remove/delete endpoints' own "after commit" shape.
/// </summary>
internal sealed class AttachmentUploadState
{
    public PendingFileWrite? Pending { get; set; }
}
