namespace FunMasters.Shared.DTOs;

/// <summary>
/// Everything the "Verdicts outstanding" panel shows: the concluded titles the member has yet to
/// judge, newest first, and what Lucian has to say about it.
/// </summary>
public class VerdictDocketDto
{
    public List<DocketEntryDto> Entries { get; set; } = [];
    public List<string> LucianRemarks { get; set; } = [];
}
