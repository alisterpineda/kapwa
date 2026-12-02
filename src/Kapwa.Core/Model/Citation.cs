namespace Kapwa.Core.Model;

public class Citation : TreeRecord
{
    public Guid SourceId { get; set; }

    public string? Book { get; set; }

    public string? Folio { get; set; }

    public string? FolioSide { get; set; }

    public string? EntryNumber { get; set; }

    public string? Film { get; set; }

    public string? ImageNumber { get; set; }

    public string? Url { get; set; }

    public DateOnly? AccessDate { get; set; }

    public string? TemplateKey { get; set; }

    public string? Fields { get; set; }

    public int? TemplateVersion { get; set; }

    public string? Notes { get; set; }
}