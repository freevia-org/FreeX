using System.Xml.Linq;

namespace FreeW.Core.Model.Tests;

public class BibliographyPersonMetadataTests
{
    private static readonly XNamespace B = "http://schemas.openxmlformats.org/officeDocument/2006/bibliography";
    private static readonly XNamespace Extension = "urn:test:extension";

    [Fact]
    public void Reconcile_ReordersUniquePeopleWithoutMovingMetadataToAnotherIdentity()
    {
        var original = XElement.Parse("""
            <NameList xmlns="http://schemas.openxmlformats.org/officeDocument/2006/bibliography" xmlns:e="urn:test:extension">
              <Person e:id="a"><Last>Arden</Last><First>Ada</First><Suffix>Jr.</Suffix></Person>
              <e:Extra />
              <Person e:id="b"><Last>Blair</Last><First>Bea</First><e:Field>second</e:Field></Person>
            </NameList>
            """);
        var result = Citations.ReconcileBibliographyNameList(original,
        [
            SourceAuthorPerson.Create("Bea", "", "Blair"),
            SourceAuthorPerson.Create("Cam", "", "Cole"),
            SourceAuthorPerson.Create("Ada", "", "Arden")
        ]);

        var rows = result.Elements(B + "Person").ToArray();
        rows.Select(p => (string?)p.Attribute(Extension + "id")).Should().Equal("b", null, "a");
        rows[0].Element(Extension + "Field")!.Value.Should().Be("second");
        rows[2].Element(B + "Suffix")!.Value.Should().Be("Jr.");
        result.Element(Extension + "Extra").Should().NotBeNull();
        original.Elements(B + "Person").Should().HaveCount(2);
    }

    [Fact]
    public void Reconcile_AmbiguousOrReplacedPeopleDoNotInheritOpaqueMetadata()
    {
        var original = new XElement(B + "NameList",
            new XElement(B + "Person", new XAttribute(Extension + "id", "a"), new XElement(B + "Last", "Arden")),
            new XElement(B + "Person", new XAttribute(Extension + "id", "b"), new XElement(B + "Last", "Arden")));
        var result = Citations.ReconcileBibliographyNameList(original,
        [
            SourceAuthorPerson.Create("", "", "Arden"),
            SourceAuthorPerson.Create("", "", "Cole")
        ]);

        result.Elements(B + "Person").Should().HaveCount(2);
        result.Descendants().Attributes(Extension + "id").Should().BeEmpty();
    }

    [Fact]
    public void Reconcile_SinglePersonEditRetainsUnmodeledFields()
    {
        var original = new XElement(B + "NameList", new XElement(B + "Person",
            new XElement(B + "Last", "Arden"), new XElement(B + "First", "Ada"),
            new XElement(B + "Suffix", "Jr.")));
        var result = Citations.ReconcileBibliographyNameList(original,
            [SourceAuthorPerson.Create("Ada", "Q.", "Arden")]);

        var person = result.Element(B + "Person")!;
        person.Element(B + "Middle")!.Value.Should().Be("Q.");
        person.Element(B + "Suffix")!.Value.Should().Be("Jr.");
        original.Descendants(B + "Middle").Should().BeEmpty();
    }
}
