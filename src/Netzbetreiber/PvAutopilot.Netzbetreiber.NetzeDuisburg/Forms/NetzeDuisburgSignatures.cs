namespace PvAutopilot.Netzbetreiber.NetzeDuisburg.Forms;

/// <summary>Rechteck auf einer Seite in PDF-Punkten (Ursprung unten links); <see cref="Page"/> ist 0-basiert.</summary>
internal readonly record struct SignatureSlot(int Page, double X, double Y, double Width, double Height);

/// <summary>
/// Wo das Unterschriftsbild des <b>Errichters</b> bzw. Installateurs/Fachplaners eingebettet wird (Entscheidung Martin, 09.12.2026).
/// Die Unterschriftsfelder des Anschlussnehmers/Anlagenbetreibers bleiben leer – auch E.1, dessen einzige Unterschrift die des
/// Anschlussnehmers ist (<c>E.1: Unterschrift des Anschlussnehmers</c>); E.2 und der Messkonzept-Auswahlbogen haben keine. Die
/// Rechtecke zentral hier; sie sind aus den Feldrechtecken bzw. den Linien der Vorlagen abgeleitet (Stand der Vorlagen siehe
/// <see cref="NetzeDuisburgFormFields"/>) und bei einer neuen Vorlagenversion zu prüfen.
/// </summary>
internal static class NetzeDuisburgSignatures
{
    public static IReadOnlyList<SignatureSlot> For(NetzeDuisburgForm form) => form switch
    {
        // Feld „E.3: Unterschrift Errichter“ (236,109)–(548,126), nach oben bis unter den Bestätigungstext erweitert.
        NetzeDuisburgForm.E3 => [new(0, 238, 110, 306, 22)],

        // Feld „E.8: Unterschrift Analgenerrichter“ (343,104)–(521,126); links daneben der Anlagenbetreiber (bleibt leer).
        NetzeDuisburgForm.E8 => [new(0, 345, 105, 174, 21)],

        // Zählerantrag: linke Spalte = Installateur („Unterschrift“ über der Beschriftung bei y = 57, Linie bei y = 62);
        // rechts der Anschlussnutzer (bleibt leer). Die Vorlage hat dort kein Formularfeld.
        NetzeDuisburgForm.Zaehlerantrag => [new(0, 36, 64, 114, 17)],

        // Mantelbogen: bewusst KEIN Bild. Das Feld heißt „Unterschrift Anschlussnutzer/Beauftragter/Bevollmächtigter“ und ist kein
        // reines Errichterfeld (Vorgabe Martin: nur Errichter-/Installateur-/Fachplanerfelder). Mit Michael klären (Seite 2, Zeile
        // zwischen den Linien bei y = 554 und y = 608, rechts neben „Ort, Datum“: x 204, y 572, 330 x 30).

        _ => [],
    };
}
