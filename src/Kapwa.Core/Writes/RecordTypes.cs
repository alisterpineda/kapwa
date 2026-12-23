using Kapwa.Core.Model;

namespace Kapwa.Core.Writes;

// The record type each tree record is audited and referenced as.
internal static class RecordTypes
{
    internal const string Source = "source";
    internal const string Citation = "citation";
    internal const string CitationName = "citation_name";
    internal const string CitationLink = "citation_link";
    internal const string CitationHolding = "citation_holding";
    internal const string CitationTranslation = "citation_translation";
    internal const string Person = "person";
    internal const string PersonName = "person_name";
    internal const string Fact = "fact";
    internal const string FactParticipant = "fact_participant";
    internal const string Relationship = "relationship";
    internal const string Association = "association";
    internal const string Repository = "repository";
    internal const string Holding = "holding";
    internal const string Place = "place";
    internal const string PlaceName = "place_name";
    internal const string NamePart = "name_part";
    internal const string ExternalId = "external_id";
    internal const string Media = "media";
    internal const string CitationImage = "citation_image";
    internal const string SourceFileHolding = "source_file_holding";
    internal const string InstanceSetting = "instance_setting";
    internal const string ResearchNote = "research_note";
    internal const string ResearchNoteLink = "research_note_link";
    internal const string DismissedIssue = "dismissed_issue";

    // Every kind of record with a page.
    internal static readonly IReadOnlyList<string> WithPage = [Person, Place, Source, Citation, Repository, ResearchNote];

    private static readonly Dictionary<Type, string> ByType = new()
    {
        [typeof(Model.Source)] = Source,
        [typeof(Model.Citation)] = Citation,
        [typeof(Model.CitationName)] = CitationName,
        [typeof(Model.CitationLink)] = CitationLink,
        [typeof(Model.CitationHolding)] = CitationHolding,
        [typeof(Model.CitationTranslation)] = CitationTranslation,
        [typeof(Model.Person)] = Person,
        [typeof(Model.PersonName)] = PersonName,
        [typeof(Model.Fact)] = Fact,
        [typeof(Model.FactParticipant)] = FactParticipant,
        [typeof(Model.Relationship)] = Relationship,
        [typeof(Model.Association)] = Association,
        [typeof(Model.Repository)] = Repository,
        [typeof(Model.Holding)] = Holding,
        [typeof(Model.Place)] = Place,
        [typeof(Model.PlaceName)] = PlaceName,
        [typeof(Model.NamePart)] = NamePart,
        [typeof(Model.ExternalId)] = ExternalId,
        [typeof(MediaItem)] = Media,
        [typeof(Model.CitationImage)] = CitationImage,
        [typeof(Model.SourceFileHolding)] = SourceFileHolding,
        [typeof(Model.InstanceSetting)] = InstanceSetting,
        [typeof(Model.ResearchNote)] = ResearchNote,
        [typeof(Model.ResearchNoteLink)] = ResearchNoteLink,
        [typeof(Model.DismissedIssue)] = DismissedIssue,
    };

    internal static string For(Type type) => ByType[type];

    // Whether a record of this type can be hidden from visitors and viewers.
    internal static bool CanBePrivate(string type) => type is Source or Citation or ResearchNote;
}
