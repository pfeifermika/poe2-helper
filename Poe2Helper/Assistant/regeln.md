# Crafting-Regeln PoE2

Stand: Patch 1.0, Liga Conquerors of Wraeclast (Dezember 2026). „Unbestätigt“ heißt: nur eine Quelle oder widersprüchlich. Das in Antworten so nennen.

## Grundregeln

- Magic: höchstens 1 Prefix und 1 Suffix. Rare: höchstens 3 und 3. Juwelen: 2 und 2 (Annahme der App).
- Dieselbe Mod-Gruppe kann nicht zweimal auf einem Item sein.
- Ein Tier kann nur kommen, wenn Item Level ≥ Level des Tiers.
- Greater und Perfect Orbs schließen Tiers unter einem Mindestlevel aus, die übrigen Gewichte bleiben im Verhältnis gleich: Exalted, Chaos und Regal 35 und 50, Transmutation und Augmentation 44 und 70. Auf Items mit kleinerem Item Level gehen sie nicht.
- Hat eine Mod-Art kein Tier ab dem Mindestlevel, kann sie trotzdem kommen. Dass es dann ihr höchstes Tier ist, sagen nur Spieler (unbestätigt), die App rechnet so.
- Gewichte stammen von poe2db (Schätzungen aus Tests). Fehlt ein Gewicht, ist die Chance unbekannt. Die App lässt solche Mods aus der Summe, die anderen Chancen sind dann etwas zu hoch.

## Currency

| Item | Wirkung |
|---|---|
| Orb of Transmutation | Normal → Magic mit 1 Mod |
| Orb of Augmentation | Magic: +1 Mod |
| Regal Orb | Magic → Rare, +1 Mod |
| Orb of Alchemy | Normal oder Magic → Rare mit 4 neuen Mods, vorhandene gehen verloren. Dass sie nacheinander aus allen freien Plätzen gezogen werden, ist eine Annahme der App |
| Exalted Orb | Rare: +1 zufälliger Mod |
| Chaos Orb | entfernt 1 zufälligen Mod, fügt 1 neuen hinzu (Seite des neuen Mods zufällig unter den freien Plätzen, unbestätigt) |
| Orb of Annulment | entfernt 1 zufälligen Mod |
| Divine Orb | würfelt die Zahlenwerte neu |
| Fracturing Orb | fixiert 1 zufälligen Mod. Das Item braucht mindestens 4 Mods, die fractured werden können, Desecrated zählen nicht, und darf noch keinen Fractured Mod haben. Die App rechnet alle gleich wahrscheinlich. Ob ein offenes Mark mitzählt, ist nicht bekannt |
| Hinekora's Lock | zeigt das Ergebnis der nächsten Currency, jede Änderung hebt das auf. Sehr teuer |
| Vaal Orb | korrumpiert, danach kein normales Crafting mehr. Immer zuletzt |

## Omen

Ein Omen im Inventar wirkt auf die nächste passende Currency und wird verbraucht. Sinistral = Prefix, Dextral = Suffix.

| Currency | Omen | Wirkung |
|---|---|---|
| Exalted Orb | Sinistral / Dextral Exaltation | fügt nur einen Prefix bzw. Suffix hinzu |
| | Greater Exaltation | fügt 2 Mods hinzu. Was bei nur einem freien Platz passiert, ist nicht bekannt, ebenso die Kombination mit Sinistral / Dextral |
| | Homogenising Exaltation | fügt einen Mod vom selben Typ wie ein vorhandener hinzu. Nur noch in Standard |
| | Catalysing Exaltation | verbraucht die Catalyst-Qualität, passende Mods werden wahrscheinlicher |
| Regal Orb | Sinistral / Dextral Coronation (*) | nur Prefix bzw. Suffix |
| Chaos Orb | Sinistral / Dextral Erasure | entfernt nur einen Prefix bzw. Suffix |
| | Whittling | entfernt den Mod mit dem niedrigsten Level |
| Orb of Annulment | Sinistral / Dextral Annulment | entfernt nur einen Prefix bzw. Suffix |
| | Greater Annulment (*) | entfernt 2 Mods |
| | Light | entfernt nur Desecrated Mods, danach geht wieder ein Bone |
| Orb of Alchemy | Sinistral / Dextral Alchemy (*) | maximale Zahl an Prefixen bzw. Suffixen |
| Perfect Essence, Alloy | Sinistral / Dextral Crystallisation | entfernt nur einen Prefix bzw. Suffix |
| Bone | Sinistral / Dextral Necromancy | nur Prefix bzw. Suffix |
| | Sovereign / Liege / Blackblooded | garantiert einen Mod von Ulaman / Amanamu / Kurgal. Nicht auf Rüstung und Juwelen. Ungeklärt: Gürtel (laut Wiki ja, laut Spieltext nein) und Köcher (keine Quelle) |
| | Abyssal Echoes | Optionen beim Aufdecken einmal neu würfeln |
| | Putrefaction | ersetzt alle Mods durch bis zu 6 verborgene und korrumpiert |
| Divine Orb | Sanctification | heiligt ein Rare, Werte 78–122 %, danach kaum noch Crafting |

(*) Droppen laut Guides nicht mehr und fehlen im Markt der Liga, also nicht einplanen.

Der Recombinator ist seit Patch 0.5.0 abgeschaltet.

## Essenzen und Alloys

- Lesser, normal und Greater: Magic → Rare mit garantiertem Mod.
- Perfect, Corrupted und Alloys: auf Rares. Entfernen einen zufälligen Mod und fügen den garantierten hinzu. Crystallisation-Omen wählt die Seite, von der entfernt wird.
- Ist die Seite des garantierten Mods voll, muss der entfernte Mod von dieser Seite kommen. Laut Maxroll kommt er immer von dort (unbestätigt, der Item-Text sagt nur „random“), die App rechnet ohne Omen mit allen Mods.
- Ein Item hat höchstens einen Crafted Mod, und Essenzen und Alloys bringen einen. Ob eine zweite Essenz den ersten ersetzt oder gar nicht geht, ist nicht bekannt. Ebenso, ob der kopierte Text Crafted Mods kennzeichnet: Die App erkennt nur Mods, die es allein aus Essenz, Alloy oder Liquid Emotion gibt. Die Rune Astrid's Creativity erlaubt einen weiteren Crafted Mod.
- Eine Essenz geht nicht, wenn ihr Mod schon drauf ist.
- Liquid Emotions: auf Rare Juwelen, wirken wie Perfect Essences und bringen einen Crafted Mod. Die mit „Ancient“ nur auf Time-Lost-Juwelen, die anderen nur auf normale. Crystallisation-Omen nennen sie nicht. Potent Liquid Contempt: Der Mod ist gleich fractured. Potent Liquid Ferocity und Contempt bringen auf normalen Juwelen einen von zwei Mods, welchen, ist nicht bekannt.
- Essence of the Breach: Der Mod ist fractured und crafted zugleich, das Item kann nicht mehr reforged werden.
- Essence of the Abyss: setzt ein Mark, das bei der nächsten Desecration immer zu einem stärkeren verborgenen Mod wird, dabei fällt kein anderer Mod weg. Dass er auf derselben Seite liegt, nimmt die App an.

## Desecration (Abyss)

- Bones: Jawbone für Waffen und Köcher, Rib für Rüstung, Collarbone für Amulett, Ring und Gürtel, Cranium für Juwelen.
- Gnawed nur bis Item Level 64, Ancient mit Mindestlevel 40.
- Der Bone fügt einen verborgenen Mod hinzu, er belegt schon einen Platz. Aufgedeckt wird im Well of Souls: 1 von 3 Optionen wählen. Dort können auch normale Mods kommen, außer ein Lord-Omen garantiert einen Lord-Mod.
- Auf vollen Items fällt dabei ein zufälliger Mod weg. Von welcher Seite, ist nicht bekannt, deshalb nennt die App keine Chance. Sicherer: vorher selbst Platz schaffen.
- Nur ein Desecrated Mod pro Item, mit einem drauf geht kein zweiter Bone. Ausnahme laut poe2db: Omen of Putrefaction.
- Desecrated Mods lassen sich nicht fracturen.
- Body Armour, Handschuhe, Stiefel und Helm haben keine Desecrated Prefixe.

## Liga: Reforging Bench, Forgemarks, Bloodvials

- Ein Mark kommt auf einen gewählten Mod eines Rares. Beim Reforge wird jeder markierte Mod durch einen zufälligen Mod derselben Seite ersetzt, der danach fractured ist. Man wählt, was weggeht, nicht was kommt.
- Forgemarks: Iron für Waffen, Hide für Rüstung und Gürtel, Gold für Ringe und Amulette, Raw Bloodstone für Juwelen. Die einfachen gehen nur bis Item Level 64, Raw Bloodstone immer. Greater mit Mindestlevel 35, Perfect 50.
- Nur ein Reforge pro Item. Mehrere Forgemarks sind möglich, aber alle vor dem Reforge. Die App rechnet jedes für sich.
- Ein gesetztes Mark steht auf dem Item, bis es am Bench reforged wird. Es belegt den Platz, ist aber noch kein Mod. Ob Chaos oder Annulment es entfernen können, ist nicht bekannt.
- Desecrated Mods lassen sich laut Guides nicht markieren.
- Items mit Fractured Mod (Fracturing Orb, Essence of the Breach) gehen nicht an den Bench.
- Bloodvial: nur auf einen Suffix, ergibt einen „of Blood“-Mod ab Item Level 65, der sonst nicht kommt. Nur ein Bloodmark pro Item. Gewichte unbekannt, die App rechnet alle gleich.
- Komaki für Waffen, Eldra für Rüstung, Rithva für Ringe und Amulette, Sevira für Gürtel und Amulette. Auf Amuletten bringen Rithva und Sevira verschiedene Mods, die Aufteilung ist aus den Spieldaten abgeleitet.
- Upgrading Marks (Sanguar Resin, Thread, Oil) verbessern einen Mod um ein Tier, nur bis Item Level 35.

## Bewährte Wege

**Essenz + Omen (Rüstung, Schmuck):** Basis mit hohem Item Level, Transmutation, Greater Essence für den wichtigsten Mod. Offene Seite mit Exalted + Sinistral/Dextral Exaltation füllen, für hohe Tiers Perfect. Schlechten Mod mit Annulment + passendem Annulment-Omen entfernen, wenn er allein auf seiner Seite ist. Letzter Platz per Desecration, am Ende Divine.

**Perfect Essence auf fertigem Rare:** mit Crystallisation-Omen auf die Seite mit dem schlechtesten Mod.

**Fracture-Craft (teure Items):** Basis mit starkem T1 und genau 4 Mods, Fracturing Orb (trifft bei 4 Mods vermutlich 1 zu 4). Danach mit Annulment ausdünnen, mit Chaos + Erasure-Omen auf der anderen Seite rollen, mit Essenz und Perfect Exalts auffüllen.

**Reforge eines fast fertigen Items (Liga):** für Rares mit 1–2 schlechten Mods. Greater oder Perfect Forgemark auf die schlechten Mods, eventuell Bloodvial auf einen schlechten Suffix. Danach den letzten Platz exalten. Reforge vor Chaos-Orbs, dann ist der neue Mod geschützt.

## Wann aufhören

- Ist das fertige Item billiger zu kaufen als der Craft: kaufen. Am Ligaanfang sind Omen oft teurer als fertige Items.
- Kein Chaos auf ein gutes Rare ohne Omen, das die guten Mods schützt.
- Vaal, Sanctify, Fracture und Reforge lassen sich nicht rückgängig machen.
- Erst an Stiefeln oder Handschuhen üben.
