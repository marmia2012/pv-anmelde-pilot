using System.IO.Compression;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using PdfSharp.Pdf;
using PdfSharp.Pdf.Advanced;
using PvAutopilot.Core.DataCard;
using PvAutopilot.Core.Submission;
using PvAutopilot.Netzbetreiber.NetzeDuisburg;
using PvAutopilot.Netzbetreiber.NetzeDuisburg.Forms;
using static PvAutopilot.Tests.Netzbetreiber.NetzeDuisburgFixtures;
using F = PvAutopilot.Netzbetreiber.NetzeDuisburg.Forms.NetzeDuisburgFormFields;

namespace PvAutopilot.Tests.Netzbetreiber;

/// <summary>Mantelbogen (Wallbox über der Schwelle), Unterschriftsbild des Errichters und Installateur-Bemerkung.</summary>
public class NetzeDuisburgMantelbogenSignatureTests
{
    private static readonly Wallbox Wallbox11 = new("Hersteller D", "Wallbox 11", 11m, 1m, "ZEREZ-W-1");

    /// <summary>Kleines gültiges PNG (4 × 2 Pixel, grau), selbst erzeugt – kein echtes Unterschriftsbild.</summary>
    internal static byte[] MiniPng()
    {
        using var raw = new MemoryStream();
        using (var z = new ZLibStream(raw, CompressionLevel.Optimal, leaveOpen: true))
            for (var row = 0; row < 2; row++)
            {
                z.WriteByte(0); // Filter none
                for (var x = 0; x < 4; x++)
                    z.WriteByte(0x40);
            }
        using var png = new MemoryStream();
        png.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        Chunk(png, "IHDR", [0, 0, 0, 4, 0, 0, 0, 2, 8, 0, 0, 0, 0]);
        Chunk(png, "IDAT", raw.ToArray());
        Chunk(png, "IEND", []);
        return png.ToArray();
    }

    private static void Chunk(Stream stream, string type, byte[] data)
    {
        var typeBytes = System.Text.Encoding.ASCII.GetBytes(type);
        stream.Write(BigEndian(data.Length));
        stream.Write(typeBytes);
        stream.Write(data);
        stream.Write(BigEndian((int)Crc32(typeBytes.Concat(data))));
    }

    private static byte[] BigEndian(int value) => [(byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value];

    private static uint Crc32(IEnumerable<byte> bytes)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in bytes)
        {
            crc ^= b;
            for (var i = 0; i < 8; i++)
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
        }
        return ~crc;
    }

    private static ErrichterSignature Signature(string? base64 = null, string? path = null) =>
        new(Options.Create(new ErrichterOptions { UnterschriftBildBase64 = base64 ?? string.Empty, UnterschriftBildPfad = path ?? string.Empty }),
            NullLogger<ErrichterSignature>.Instance);

    private static NetzeDuisburgFormGenerator Gen(ErrichterSignature? signature = null) =>
        new(NullLogger<NetzeDuisburgFormGenerator>.Instance, signature);

    private static NetzeDuisburgFormGenerator GenWithPng() => Gen(Signature(Convert.ToBase64String(MiniPng())));

    /// <summary>Anzahl Bild-XObjects auf der Seite (Seiteninhalt, nicht Formularfelder).</summary>
    private static int Images(byte[] pdf, int page)
    {
        var document = PdfReadback.Of(pdf).Document;
        var xobjects = document.Pages[page].Resources.Elements.GetDictionary("/XObject");
        if (xobjects is null)
            return 0;
        return xobjects.Elements.Values
            .Select(v => (v as PdfReference)?.Value as PdfDictionary ?? v as PdfDictionary)
            .Count(d => d?.Elements.GetName("/Subtype") == "/Image");
    }

    // ---- Unterschriftsbild ----

    [Fact]
    public void Signature_is_embedded_only_in_errichter_forms()
    {
        var with = GenWithPng();
        var without = Gen();
        var card = Card(speicher: Speicher);

        Assert.Equal(Images(without.CreateE3(card, []).Content, 0) + 1, Images(with.CreateE3(card, []).Content, 0));
        Assert.Equal(Images(without.CreateE8(card, Heute).Content, 0) + 1, Images(with.CreateE8(card, Heute).Content, 0));
        Assert.Equal(Images(without.CreateZaehlerantrag(card, Zaehler(), 1).Content, 0) + 1,
            Images(with.CreateZaehlerantrag(card, Zaehler(), 1).Content, 0));
        // Mantelbogen: kein Bild (Feld ist kein reines Errichterfeld).
        Assert.Equal(Images(without.CreateMantelbogen(card).Content, 1), Images(with.CreateMantelbogen(card).Content, 1));

        // Anschlussnehmer-Unterschrift (E.1) und E.2 bleiben ohne Bild.
        Assert.Equal(Images(without.CreateE1(card, [], Heute).Content, 0), Images(with.CreateE1(card, [], Heute).Content, 0));
        Assert.Equal(Images(without.CreateE2(card).Content, 0), Images(with.CreateE2(card).Content, 0));
    }

    [Fact]
    public void Missing_signature_leaves_the_forms_unsigned_without_error()
    {
        var gen = Gen(Signature());

        Assert.NotEmpty(gen.CreateE3(Card(speicher: Speicher), []).Content);
        Assert.False(Signature().IsConfigured);
    }

    [Fact]
    public void Invalid_signature_image_is_configured_but_not_loaded()
    {
        var invalid = Signature(Convert.ToBase64String([1, 2, 3, 4]));

        Assert.True(invalid.IsConfigured);
        Assert.Null(invalid.Image);
        Assert.NotEmpty(Gen(invalid).CreateE8(Card(), Heute).Content);
    }

    [Fact]
    public void Signature_file_wins_over_base64()
    {
        var path = Path.Combine(Path.GetTempPath(), $"sig-{Guid.NewGuid():N}.png");
        File.WriteAllBytes(path, MiniPng());
        try
        {
            var signature = Signature(Convert.ToBase64String([1, 2, 3]), path);

            Assert.Equal(SignatureImageFormat.Png, signature.Image?.Format);
        }
        finally
        {
            File.Delete(path);
        }
    }

    // ---- Mantelbogen ----

    [Fact]
    public void Mantelbogen_fills_separate_meter_mk2_and_errichter_as_fachplaner()
    {
        var card = PortalCard() with { Wallbox = Wallbox11 };

        var read = PdfReadback.Of(Gen().CreateMantelbogen(card).Content);

        Assert.Equal(F.Mantelbogen.SeparaterZaehlerOption.Ja, read.Radio(F.Mantelbogen.SeparaterZaehler));
        Assert.Equal("MK 2", read.Text(F.Mantelbogen.GewuenschtesMesskonzept));
        Assert.Equal(F.Mantelbogen.FachunternehmenOption.Fachplaner, read.Radio(F.Mantelbogen.Fachunternehmen));
        Assert.Equal("Sonnenschein Elektro GmbH", read.Text(F.Mantelbogen.FachFirma));
        Assert.Equal("Petra Sonnenschein", read.Text(F.Mantelbogen.FachAnsprechpartner));
        Assert.Equal("Jürgen Müller-Lüdenscheidt", read.Text(F.Mantelbogen.NehmerName));
        Assert.Equal("47228 Duisburg", read.Text(F.Mantelbogen.ObjektPlzOrt));
        Assert.Contains("11 kW", read.Text(F.Mantelbogen.Bemerkungen));
        Assert.Contains("ZEREZ-W-1", read.Text(F.Mantelbogen.Bemerkungen));
        Assert.Null(read.Text(F.Mantelbogen.OrtDatum));
    }

    [Theory]
    [InlineData(4.2, false)]
    [InlineData(4.3, true)]
    [InlineData(11, true)]
    public async Task Mantelbogen_is_part_of_the_package_only_above_the_threshold(double kw, bool expected)
    {
        var card = Card() with { Wallbox = Wallbox11 with { LeistungKw = (decimal)kw } };

        var package = await Adapter().PrepareAsync(SubmissionKind.Netzanmeldung, Process(card), default);

        Assert.Equal(expected, package.Documents.Any(d => d.FileName == NetzeDuisburgTemplates.FileName(NetzeDuisburgForm.Mantelbogen)));
    }

    [Fact]
    public async Task Mantelbogen_threshold_is_configurable_and_no_wallbox_means_no_mantelbogen()
    {
        var strict = Adapter(new NetzeDuisburgOptions { MantelbogenWallboxKw = 2m });
        var card = Card() with { Wallbox = Wallbox11 with { LeistungKw = 3m } };

        var with = await strict.PrepareAsync(SubmissionKind.Netzanmeldung, Process(card), default);
        var without = await strict.PrepareAsync(SubmissionKind.Netzanmeldung, Process(Card()), default);

        Assert.Contains(with.Documents, d => d.FileName.StartsWith("Mantelbogen"));
        Assert.DoesNotContain(without.Documents, d => d.FileName.StartsWith("Mantelbogen"));
    }

    // ---- Bemerkung des Installateurs / ZEREZ-ID ----

    [Fact]
    public void Installateur_remark_always_names_the_plant_and_adds_main_meter_on_fertigmeldung()
    {
        var card = Card();

        Assert.Equal("PV-Anlage 9 kWp – Netzanmeldung Erzeugungsanlage", NetzeDuisburgFormGenerator.InstallateurBemerkung(card, fertigmeldung: false));
        Assert.Equal($"PV-Anlage 9 kWp – Netzanmeldung Erzeugungsanlage; Hauptzähler {Hauptzaehlernummer}",
            NetzeDuisburgFormGenerator.InstallateurBemerkung(card, fertigmeldung: true));
    }

    [Fact]
    public void Zerez_ids_land_in_the_remarks_of_e2_and_e3()
    {
        var card = Card(speicher: Speicher with { ZerezId = "ZEREZ-S-9" }) with
        {
            Wechselrichter = [new WechselrichterPosition("Hersteller B", "WR 8K", null, 8000, 1, 8m, 3, ZerezId: "ZEREZ-WR-7")],
        };

        var e2 = PdfReadback.Of(Gen().CreateE2(card).Content);
        var e3 = PdfReadback.Of(Gen().CreateE3(card, []).Content);

        Assert.Contains(F.E2.Bemerkungen.Select(e2.Text), t => t?.Contains("ZEREZ-WR-7") == true);
        Assert.Contains("ZEREZ-S-9", e3.Text(F.E3.Bemerkungen));
    }
}
