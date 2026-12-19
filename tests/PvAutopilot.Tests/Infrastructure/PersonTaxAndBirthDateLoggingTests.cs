using PvAutopilot.Core.DataCard;
using PvAutopilot.Core.Processes;
using PvAutopilot.Infrastructure.Logging;
using PvAutopilot.Infrastructure.Persistence;
using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace PvAutopilot.Tests.Infrastructure;

/// <summary>A5: Steuernummer und Geburtsdatum sind personenbezogen (maskiert im Log) und bleiben in der Datenbank erhalten.</summary>
public class PersonTaxAndBirthDateLoggingTests
{
    private const string Steuernummer = "134/5678/9012";

    private static NabDataCard CardWith(Person person) => TestData.Card() with { Anlagenbetreiber = person };

    private static Person PersonWithNewFields() =>
        new("Frau", "Erika", "Mustermann", "erika@example.org", "0203 1", "DE00123", Steuernummer, new DateOnly(1985, 3, 17));

    [Fact]
    public void Tax_number_and_birth_date_are_masked_when_the_card_is_logged()
    {
        var sink = new CollectingSink();
        using var logger = new LoggerConfiguration().Destructure.With<PersonalDataDestructuringPolicy>().WriteTo.Sink(sink).CreateLogger();

        logger.Information("Karte {@Card}", CardWith(PersonWithNewFields()));

        var rendered = sink.Events.Single().Properties["Card"].ToString();
        Assert.DoesNotContain(Steuernummer, rendered);
        Assert.DoesNotContain("134/5678", rendered);
        Assert.DoesNotContain("1985", rendered);
        Assert.DoesNotContain("17.03", rendered);
        Assert.Contains("47051", rendered);
    }

    [Fact]
    public void Tax_number_and_birth_date_are_masked_when_the_person_is_logged_directly()
    {
        var sink = new CollectingSink();
        using var logger = new LoggerConfiguration().Destructure.With<PersonalDataDestructuringPolicy>().WriteTo.Sink(sink).CreateLogger();

        logger.Information("Person {@Person}", PersonWithNewFields());

        var rendered = sink.Events.Single().Properties["Person"].ToString();
        Assert.DoesNotContain(Steuernummer, rendered);
        Assert.DoesNotContain("1985", rendered);
        Assert.DoesNotContain("Mustermann", rendered);
    }

    [Fact]
    public void Person_without_the_new_fields_stays_valid_and_empty()
    {
        var person = new Person("Frau", "Erika", "Mustermann", null, null, null);

        Assert.Null(person.Steuernummer);
        Assert.Null(person.Geburtsdatum);
    }

    [Fact]
    public void Tax_number_and_birth_date_survive_the_database_json_round_trip()
    {
        using var db = new DesignTimeDbContextFactory().CreateDbContext([]);
        var converter = db.Model.FindEntityType(typeof(AnmeldeProcess))!.FindProperty(nameof(AnmeldeProcess.DataCard))!.GetValueConverter()!;
        var card = CardWith(PersonWithNewFields());

        var restored = (NabDataCard)converter.ConvertFromProvider((string)converter.ConvertToProvider(card)!)!;

        Assert.Equal(Steuernummer, restored.Anlagenbetreiber!.Steuernummer);
        Assert.Equal(new DateOnly(1985, 3, 17), restored.Anlagenbetreiber.Geburtsdatum);
    }

    [Fact]
    public void Old_stored_card_json_without_the_new_fields_still_loads()
    {
        using var db = new DesignTimeDbContextFactory().CreateDbContext([]);
        var converter = db.Model.FindEntityType(typeof(AnmeldeProcess))!.FindProperty(nameof(AnmeldeProcess.DataCard))!.GetValueConverter()!;
        var oldJson = (string)converter.ConvertToProvider(CardWith(new Person("Frau", "Erika", "Mustermann", null, null, null)))!;
        // Felder aus dem Altbestand entfernen: Schlüssel fehlen ganz.
        oldJson = oldJson.Replace("\"Steuernummer\":null,", string.Empty, StringComparison.Ordinal)
            .Replace(",\"Steuernummer\":null", string.Empty, StringComparison.Ordinal)
            .Replace("\"Geburtsdatum\":null,", string.Empty, StringComparison.Ordinal)
            .Replace(",\"Geburtsdatum\":null", string.Empty, StringComparison.Ordinal);

        var restored = (NabDataCard)converter.ConvertFromProvider(oldJson)!;

        Assert.Equal("Erika", restored.Anlagenbetreiber!.Vorname);
        Assert.Null(restored.Anlagenbetreiber.Steuernummer);
        Assert.Null(restored.Anlagenbetreiber.Geburtsdatum);
    }

    private sealed class CollectingSink : ILogEventSink
    {
        public List<LogEvent> Events { get; } = [];
        public void Emit(LogEvent logEvent) => Events.Add(logEvent);
    }
}
