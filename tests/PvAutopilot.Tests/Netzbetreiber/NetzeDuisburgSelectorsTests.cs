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
