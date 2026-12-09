using PvAutopilot.Core.DataCard;
using PvAutopilot.Netzbetreiber.NetzeDuisburg.Channels;
using PvAutopilot.Netzbetreiber.NetzeDuisburg.Forms;

namespace PvAutopilot.Tests.Netzbetreiber;

/// <summary>Zentrale Selektoren Netze Duisburg: Stand der Aufnahme und Upload-Zeilen.</summary>
public class NetzeDuisburgSelectorsTests
{
    [Fact]
    public void Current_state_can_rehearse_but_not_submit()
    {
        Assert.True(NetzeDuisburgSelectors.CanRehearse);
        Assert.False(NetzeDuisburgSelectors.CanSubmit);
    }

    [Theory]
    [InlineData(NetzeDuisburgForm.E1)]
    [InlineData(NetzeDuisburgForm.E2)]
    public void Recorded_form_rows_have_a_locator(NetzeDuisburgForm form)
    {
        Assert.True(NetzeDuisburgSelectors.UploadFor(form, null).IsSet);
    }

    [Fact]
    public void E1_and_E2_use_different_rows()
    {
        Assert.NotEqual(NetzeDuisburgSelectors.UploadFor(NetzeDuisburgForm.E1, null).Css,
            NetzeDuisburgSelectors.UploadFor(NetzeDuisburgForm.E2, null).Css);
    }

    [Fact]
    public void Unknown_form_or_kind_gives_no_locator()
    {
        Assert.False(NetzeDuisburgSelectors.UploadFor(NetzeDuisburgForm.E8, null).IsSet);
        Assert.False(NetzeDuisburgSelectors.UploadFor(NetzeDuisburgForm.E3, null).IsSet);
        Assert.False(NetzeDuisburgSelectors.UploadFor(null, DocumentKind.Schaltplan).IsSet);
        Assert.False(NetzeDuisburgSelectors.UploadFor(null, null).IsSet);
        Assert.Same(PortalLocator.None, NetzeDuisburgSelectors.UploadFor(null, null));
    }

    [Fact]
    public void Empty_locator_is_not_set_and_cannot_be_resolved()
    {
        Assert.False(PortalLocator.None.IsSet);
        Assert.Equal("None", PortalLocator.None.ToString());
        Assert.Throws<InvalidOperationException>(() => PortalLocator.None.Resolve((Microsoft.Playwright.ILocator)null!));
    }

    [Fact]
    public void Locator_kinds_are_set()
    {
        Assert.True(PortalLocator.ByCss("[id$='x']").IsSet);
        Assert.True(PortalLocator.ByText("Weiter").IsSet);
        Assert.True(PortalLocator.ByRole(Microsoft.Playwright.AriaRole.Button, "Weiter").IsSet);
        Assert.True(PortalLocator.ByRole(Microsoft.Playwright.AriaRole.Dialog).IsSet);
    }

    [Fact]
    public void Messkonzept_numbers_are_the_catalog_numbers()
    {
        Assert.Equal(
            [NetzeDuisburgMesskonzepte.Mk1, NetzeDuisburgMesskonzepte.Mk2, NetzeDuisburgMesskonzepte.Mk3, NetzeDuisburgMesskonzepte.Mk8],
            NetzeDuisburgMesskonzepte.Nummern.Order());
    }

    [Fact]
    public void Messkonzept_mapping_is_shared_and_ignores_case_and_blanks()
    {
        Assert.Equal(NetzeDuisburgMesskonzepte.Mk2, NetzeDuisburgMesskonzepte.Nummer("  überschusseinspeisung – zweirichtungszähler "));
        Assert.Null(NetzeDuisburgMesskonzepte.Nummer(NetzeDuisburgMesskonzepte.Sonstiges));
        Assert.Null(NetzeDuisburgMesskonzepte.Nummer(null));
        Assert.True(NetzeDuisburgMesskonzepte.IsSonstiges(" sonstiges (siehe bemerkung) "));
    }

    // ---- Upload-Zeilen (W4) ----

    [Theory]
    [InlineData(NetzeDuisburgForm.E1, "1")]
    [InlineData(NetzeDuisburgForm.E2, "2")]
    public void Upload_rows_use_the_row_index_without_a_fixed_table_number(NetzeDuisburgForm form, string index)
    {
        var css = NetzeDuisburgSelectors.UploadFor(form, null).Css!;

        Assert.DoesNotContain("__table1", css);
        Assert.Contains("input[type='file']", css);
        Assert.Contains("[id*='-__table']", css);
        Assert.EndsWith($"[id$='-{index}-fu']", css);
    }

    [Fact]
    public void Upload_area_is_set_for_waiting_after_weiter()
    {
        Assert.True(NetzeDuisburgSelectors.Upload.Bereich.IsSet);
    }

    // ---- CanSubmit-Bausteine (K3) ----

    [Fact]
    public void Attachment_rows_cover_every_document_kind_of_the_netzanmeldung_including_required_ones()
    {
        foreach (var kind in NetzeDuisburgAdapterKinds())
            Assert.True(NetzeDuisburgSelectors.Upload.Anhaenge.ContainsKey(kind), kind.ToString());
    }

    private static IEnumerable<DocumentKind> NetzeDuisburgAdapterKinds() =>
        PvAutopilot.Netzbetreiber.NetzeDuisburg.NetzeDuisburgAdapter.NetzanmeldungAttachments
            .Concat(PvAutopilot.Netzbetreiber.NetzeDuisburg.NetzeDuisburgOptions.DefaultRequiredAttachments);

    [Fact]
    public void Salutation_frau_and_most_legal_forms_are_still_unrecorded()
    {
        Assert.Equal("Herr", NetzeDuisburgSelectors.Optionen.Anrede["Herr"]);
        Assert.Equal(string.Empty, NetzeDuisburgSelectors.Optionen.Anrede["Frau"]);
        Assert.Equal("GmbH", NetzeDuisburgSelectors.Optionen.Rechtsform["GmbH"]);
        Assert.Equal(string.Empty, NetzeDuisburgSelectors.Optionen.Rechtsform["AG"]);
    }

    // ---- Absenden: sicher nicht geklickt (W1) ----

    [Fact]
    public void Timeouts_playwright_errors_cancellation_and_missing_selectors_are_safely_not_clicked()
    {
        Assert.True(PlaywrightNetzeDuisburgPortalSession.IsSafelyNotClicked(new TimeoutException("t")));
        Assert.True(PlaywrightNetzeDuisburgPortalSession.IsSafelyNotClicked(new Microsoft.Playwright.PlaywrightException("p")));
        Assert.True(PlaywrightNetzeDuisburgPortalSession.IsSafelyNotClicked(new OperationCanceledException()));
        Assert.True(PlaywrightNetzeDuisburgPortalSession.IsSafelyNotClicked(new TaskCanceledException()));
        Assert.True(PlaywrightNetzeDuisburgPortalSession.IsSafelyNotClicked(new InvalidOperationException("i")));
    }

    [Theory]
    [InlineData(typeof(IOException))]
    [InlineData(typeof(NullReferenceException))]
    [InlineData(typeof(ArgumentException))]
    public void Foreign_exceptions_are_not_safely_not_clicked(Type type)
    {
        var ex = (Exception)Activator.CreateInstance(type)!;

        Assert.False(PlaywrightNetzeDuisburgPortalSession.IsSafelyNotClicked(ex));
    }

    // ---- PortalUpload (K6) ----

    [Fact]
    public void PortalUpload_ToString_hides_the_file_name()
    {
        var upload = new PortalUpload(DocumentKind.Schaltplan, "Mueller-Schaltplan.pdf", "application/pdf", [1], NetzeDuisburgForm.E1);

        Assert.DoesNotContain("Mueller", upload.ToString());
        Assert.DoesNotContain(".pdf", upload.ToString());
        Assert.Contains("Schaltplan", upload.ToString());
    }

    // ---- FormOf ----

    [Theory]
    [InlineData(NetzeDuisburgForm.E1)]
    [InlineData(NetzeDuisburgForm.E2)]
    [InlineData(NetzeDuisburgForm.E3)]
    [InlineData(NetzeDuisburgForm.E8)]
    [InlineData(NetzeDuisburgForm.Zaehlerantrag)]
    public void FormOf_recognises_the_generated_file_name(NetzeDuisburgForm form)
    {
        Assert.Equal(form, NetzeDuisburgTemplates.FormOf(NetzeDuisburgTemplates.FileName(form)));
        Assert.Equal(form, NetzeDuisburgTemplates.FormOf(NetzeDuisburgTemplates.FileName(form).ToUpperInvariant()));
    }

    [Theory]
    [InlineData("Zaehlerantrag_1.pdf")]
    [InlineData("Zaehlerantrag_2.pdf")]
    public void FormOf_recognises_numbered_meter_applications(string fileName)
    {
        Assert.Equal(NetzeDuisburgForm.Zaehlerantrag, NetzeDuisburgTemplates.FormOf(fileName));
    }

    [Theory]
    [InlineData("Vollmacht-Mueller.pdf")]
    [InlineData("E1.pdf")]
    [InlineData("E1_Antragstellung.docx")]
    [InlineData("")]
    public void FormOf_returns_null_for_foreign_names(string fileName)
    {
        Assert.Null(NetzeDuisburgTemplates.FormOf(fileName));
    }
}
