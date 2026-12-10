using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using PdfSharp.Pdf;
using PdfSharp.Pdf.Advanced;
using PdfSharp.Pdf.IO;
using PvAutopilot.Core.DataCard;
using PvAutopilot.Core.Registry;
using PvAutopilot.Core.Sources;
using PvAutopilot.Core.Submission;
using PvAutopilot.Netzbetreiber.NetzeDuisburg;
using PvAutopilot.Netzbetreiber.NetzeDuisburg.Channels;
using PvAutopilot.Netzbetreiber.NetzeDuisburg.Forms;
using PvAutopilot.Sources.Reonic.Api;
using PvAutopilot.Sources.Reonic.Checklist;
using PvAutopilot.Sources.Reonic.Mapping;
using PvAutopilot.Sources.Zerez;
using static PvAutopilot.Tests.Netzbetreiber.NetzeDuisburgFixtures;
using static PvAutopilot.Tests.Sources.Reonic.ChecklistFactory;
using F = PvAutopilot.Netzbetreiber.NetzeDuisburg.Forms.NetzeDuisburgFormFields;

namespace PvAutopilot.Tests.Netzbetreiber;

/// <summary>Review 10.12.: Mantelbogen-Vorabprüfung, Unterschrift-Slots, ZEREZ-Leser, Checklisten-Typen, ID-Normalisierung.</summary>
public class NetzeDuisburgReviewFixBTests
{
    private static readonly Wallbox Wallbox11 = new("Hersteller D", "Wallbox 11", 11m);

    private static NetzeDuisburgAdapter AdapterFor(SubmissionMode mode, bool rowKnown = false, NetzeDuisburgChannelKind channel = NetzeDuisburgChannelKind.Portal) =>
        new(Options.Create(new NetzeDuisburgOptions { Channel = channel }), new NetzeDuisburgMailChannel(), PortalChannel(),
            Generator(), NullLogger<NetzeDuisburgAdapter>.Instance, Options.Create(new SubmissionOptions { Mode = mode }))
        { MantelbogenUploadKnown = rowKnown };

    // ---- W3 ----

    [Theory]
    [InlineData(SubmissionMode.Review, false, 11, true)]
    [InlineData(SubmissionMode.Live, false, 11, true)]
    [InlineData(SubmissionMode.DryRun, false, 11, false)] // nur Warnung
    [InlineData(SubmissionMode.Review, true, 11, false)] // Zeile bekannt
    [InlineData(SubmissionMode.Review, false, 4, false)] // unter der Schwelle
    public void Mantelbogen_without_portal_row_is_a_problem_before_the_portal_is_touched(SubmissionMode mode, bool rowKnown, double kw, bool expected)
    {
        var card = Card() with { Wallbox = Wallbox11 with { LeistungKw = (decimal)kw } };

        var problems = AdapterFor(mode, rowKnown).Validate(SubmissionKind.Netzanmeldung, card);

        Assert.Equal(expected, problems.Any(p => p.Contains("Mantelbogen")));
    }

    [Fact]
    public void Mail_channel_does_not_need_a_portal_row()
    {
        var card = Card() with { Wallbox = Wallbox11 };

        var problems = AdapterFor(SubmissionMode.Review, channel: NetzeDuisburgChannelKind.Mail).Validate(SubmissionKind.Netzanmeldung, card);

        Assert.DoesNotContain(problems, p => p.Contains("Mantelbogen"));
    }

    // ---- W4 ----

    [Fact]
    public void Mantelbogen_and_e1_get_the_signature_slot_as_bevollmaechtigter_and_e2_does_not()
    {
        Assert.Equal(1, Assert.Single(NetzeDuisburgSignatures.For(NetzeDuisburgForm.Mantelbogen)).Page);
        Assert.Equal(0, Assert.Single(NetzeDuisburgSignatures.For(NetzeDuisburgForm.E1)).Page);
        Assert.Empty(NetzeDuisburgSignatures.For(NetzeDuisburgForm.E2));
        Assert.Single(NetzeDuisburgSignatures.For(NetzeDuisburgForm.E3));
        Assert.Single(NetzeDuisburgSignatures.For(NetzeDuisburgForm.E8));
        Assert.Single(NetzeDuisburgSignatures.For(NetzeDuisburgForm.Zaehlerantrag));
    }

    [Theory]
    [InlineData(NetzeDuisburgForm.E3)]
    [InlineData(NetzeDuisburgForm.E8)]
    [InlineData(NetzeDuisburgForm.Zaehlerantrag)]
    [InlineData(NetzeDuisburgForm.Mantelbogen)]
    public void Signature_rectangle_does_not_overlap_any_other_signature_field(NetzeDuisburgForm form)
    {
        var errichterFields = new[] { F.E3.UnterschriftErrichter, F.E8.UnterschriftErrichter };
        var widgets = Widgets(form);

        foreach (var slot in NetzeDuisburgSignatures.For(form))
        {
            var others = widgets.Where(w => w.Page == slot.Page && w.Name.Contains("Unterschrift", StringComparison.OrdinalIgnoreCase)
                && !errichterFields.Contains(w.Name));
            foreach (var other in others)
                Assert.False(Overlaps(slot, other), $"Slot überlappt das Feld {other.Name}");
        }
    }

    [Fact]
    public void E1_signature_lies_inside_the_anschlussnehmer_field_and_leaves_datum_ort_free()
    {
        var slot = Assert.Single(NetzeDuisburgSignatures.For(NetzeDuisburgForm.E1));
        var widgets = Widgets(NetzeDuisburgForm.E1);
        var feld = widgets.Single(w => w.Name == F.E1.Unterschrift);
        var datumOrt = widgets.Single(w => w.Name == F.E1.DatumOrt);

        Assert.Equal(feld.Page, slot.Page);
        Assert.True(slot.X >= feld.X1 && slot.X + slot.Width <= feld.X2 && slot.Y >= feld.Y1 && slot.Y + slot.Height <= feld.Y2,
            "Slot liegt nicht im Feld der Anschlussnehmer-Unterschrift");
        Assert.False(Overlaps(slot, datumOrt), "Slot überlappt „Datum, Ort“");
    }

    [Fact]
    public void E8_signature_does_not_cover_the_anlagenbetreiber_field()
    {
        var slot = Assert.Single(NetzeDuisburgSignatures.For(NetzeDuisburgForm.E8));
        var betreiber = Widgets(NetzeDuisburgForm.E8).Single(w => w.Name == F.E8.UnterschriftBetreiber);
        var errichter = Widgets(NetzeDuisburgForm.E8).Single(w => w.Name == F.E8.UnterschriftErrichter);

        Assert.False(Overlaps(slot, betreiber));
        Assert.True(Overlaps(slot, errichter)); // das Bild liegt im Errichterfeld
    }

    private sealed record Widget(string Name, int Page, double X1, double Y1, double X2, double Y2);

    private static bool Overlaps(SignatureSlot s, Widget w) =>
        s.X < w.X2 && s.X + s.Width > w.X1 && s.Y < w.Y2 && s.Y + s.Height > w.Y1;

    private static List<Widget> Widgets(NetzeDuisburgForm form)
    {
        using var stream = NetzeDuisburgTemplates.Open(form);
        using var doc = PdfReader.Open(stream, PdfDocumentOpenMode.Import);
        var result = new List<Widget>();
        for (var p = 0; p < doc.PageCount; p++)
        {
            var annots = doc.Pages[p].Elements.GetArray("/Annots");
            if (annots is null)
                continue;
            foreach (var item in annots.Elements)
            {
                var d = (item as PdfReference)?.Value as PdfDictionary ?? item as PdfDictionary;
                var rect = d?.Elements.GetArray("/Rect");
                if (d is null || rect is null || rect.Elements.Count != 4)
                    continue;
                var n = rect.Elements.Select(e => e switch { PdfReal r => r.Value, PdfInteger i => (double)i.Value, _ => 0d }).ToArray();
                result.Add(new Widget(FullName(d), p, Math.Min(n[0], n[2]), Math.Min(n[1], n[3]), Math.Max(n[0], n[2]), Math.Max(n[1], n[3])));
            }
        }
        return result;
    }

    private static string FullName(PdfDictionary d)
    {
        var parts = new List<string>();
        for (var node = d; node is not null;)
        {
            if (node.Elements.GetString("/T") is { Length: > 0 } t)
                parts.Insert(0, t);
            var parent = node.Elements["/Parent"];
            node = (parent as PdfReference)?.Value as PdfDictionary ?? parent as PdfDictionary;
        }
        return string.Join('.', parts);
    }

    // ---- W6 ----

    [Theory]
    [InlineData("E-1", "E-1", true)]
    [InlineData("E-1", " e-1 ", true)]
    [InlineData("E-1", "E-10", false)]
    [InlineData("E-1", "XE-1", false)]
    [InlineData("E-1", null, false)]
    [InlineData("E-1", " ", false)]
    public void Reader_accepts_only_the_exact_unit_code(string wanted, string? read, bool expected)
    {
        Assert.Equal(expected, PlaywrightUnitRegister.IsExactMatch(wanted, read));
    }

    private sealed class ThrowingRegister : IUnitRegister
    {
        public bool IsActive => true;
        public Task<RegisteredUnit?> FindAsync(string zerezId, CancellationToken ct) => throw new InvalidOperationException("Seiteninhalt Mustermann");
    }

    private sealed class Crm(CrmProjectData data) : ICrmProjectSource
    {
        public Task<CrmProjectData> GetProjectAsync(string crmProjectId, CancellationToken ct) => Task.FromResult(data);
    }

    private sealed class Planning(PlanningData data) : IPlanningDataSource
    {
        public Task<PlanningData> GetPlanningDataAsync(string planningProjectId, CancellationToken ct, string? signatureRequestId = null) => Task.FromResult(data);
    }

    [Fact]
    public async Task Reader_failure_falls_back_to_catalog_with_a_warning_and_no_block()
    {
        var plan = new PlanningData
        {
            Installationsart = Installationsart.Neuerrichtung,
            Hauptzaehlernummer = "1ESY0000000001",
            Module = [new ModulPosition("H", "Modul", 450, 20)],
            Wechselrichter = [new WechselrichterPosition("B", "WR", null, 8000, 1, 7m, 3, ZerezId: "E-9")],
        };
        var crm = new CrmProjectData
        {
            PlanningProjectId = "r-1",
            Anlagenbetreiber = TestData.Card().Anlagenbetreiber,
            Anlagenadresse = TestData.Card().Anlagenadresse,
            Errichter = TestData.Card().Errichter,
        };
        var units = new UnitRegisterService(new ThrowingRegister(), new PvAutopilot.Tests.Core.InMemoryZerezUnitStore(), TimeProvider.System,
            NullLogger<UnitRegisterService>.Instance);
        var aggregator = new NabDataCardAggregator(new Crm(crm), new Planning(plan), new PvAutopilot.Tests.Core.NoProductDocuments(),
            Options.Create(new ErrichterOptions()), null, units, NullLogger<NabDataCardAggregator>.Instance);

        var result = await aggregator.AggregateAsync("crm-1", default);

        Assert.NotNull(result.Card);
        Assert.Equal(7m, result.Card!.Wechselrichter[0].ScheinleistungKva);
        var warning = Assert.Single(result.Warnings, w => w.Contains("ZEREZ"));
        Assert.Contains("InvalidOperationException", warning);
        Assert.DoesNotContain("Mustermann", warning);
    }

    // ---- Klein ----

    [Fact]
    public void Known_title_with_unexpected_type_is_reported_not_silently_empty()
    {
        var items = Complete();
        items[Sources.Reonic.KaskadeKey] = new ReonicChecklistItem("checkboxes", "Ist eine Kaskadenschaltung geplant?", null, null, false);

        var data = ChecklistMapper.Map(ChecklistValues.Parse(Checklist(items.Values), NetzanmeldungChecklist.TitleFallback));

        Assert.Contains(data.Problems, p => p.Contains("na.kaskade") && p.Contains("checkboxes") && p.Contains("unerwarteten Typ"));
    }

    [Fact]
    public void Id_normalization_is_shared_between_service_and_store()
    {
        var long_ = new string('x', 150);

        Assert.Equal(UnitRegisterService.MaxIdLength, UnitRegisterService.Normalize($" {long_} ").Length);
        Assert.Equal("E-1", UnitRegisterService.Normalize(" E-1 "));
        Assert.Equal(UnitRegisterService.Normalize(long_), PvAutopilot.Infrastructure.Persistence.EfZerezUnitStore.Normalize(long_));
    }
}

file static class Sources
{
    public static class Reonic
    {
        public const string KaskadeKey = "na.kaskade";
    }
}
