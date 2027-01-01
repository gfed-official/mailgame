// Performative Mail music, written in Strudel: one original piece per phase.
// All four open on or return to the "mail call" (sol do re sol: A D E A in D, D G A D in G) and share one cartoon band.
// Keys are D major, G major and D minor, so the game's D, E, G and A sound effects fit over all of them.
// One cycle = one bar of 4/4. bpm, swing and stems are read by the exporter. (Single quotes keep Strudel from parsing text as patterns.)
const sec = (name, lead, chords, tune, o = {}) => ({ name, lead: lead.split(' '), chords: chords.split(' '), tune: tune.split(' | '), ...o })

const PREP = [ // a stroll: easy swing, walking bass, brushes
 sec('Stroll', 'clarinet', 'D6 B7 Em7 A7 D6 B7 Em7/A7 D6', 'a4 ~ d5 e5 a5@2 f#5 a5 | b5@2 a5 f#5 d#5@2 ~@2 | e5 ~ g5 b5@2 g5 e5 ~ | c#5@2 e5 g5@3 ~@2 | f#5 ~ a5 f#5 d5@2 a4 d5 | d#5@2 f#5 b5@3 ~@2 | g5 f#5 e5 d5 c#5 b4 a4 c#5 | d5@3 ~ ~ a4 b4 c#5'),
 sec('Lampposts', 'vibraphone', 'G6 G#dim D6 B7 E7 E7 A7 A7', 'b4 ~ d5 g5@2 d5 b4 ~ | b4 ~ d5 g#5@2 f5 d5 ~ | a4 ~ d5 f#5@2 d5 a4 ~ | b4@2 d#5 f#5 a5@2 ~@2 | g#5 ~ e5 ~ b4 d5 e5 g#5 | b5@3 g#5 e5@2 ~@2 | c#5 d5 d#5 e5 g5@2 e5 c#5 | a4@2 ~ a4 b4 c#5 d5 e5'),
 sec('Stroll again', 'flute', 'D6 B7 Em7 A7 D6 B7 Em7/A7 D7', 'f#5 a4 d5 e5 a5 f#5 d5 f#5 | b5 a5 f#5 d#5 b4@2 ~@2 | ~ e5 g5 b5 d6@2 b5 g5 | c#6@2 a5 g5 e5@2 ~@2 | a5 ~ f#5 a5 d6@2 a5 f#5 | b5 ~ f#5 ~ d#5@2 b4@2 | e5 g5 f#5 e5 c#5 e5 d5 c#5 | d5@2 a4 d5 f#5@2 ~@2'),
 sec('Old mail truck', 'bassoon', 'G6 Gm6 D6 B7 Em7 G#dim D6/B7 E7/A7', 'd4@2 g4 b4@2 a4 g4 e4 | d4@2 g4 a#4@2 a4 g4 e4 | f#4@3 a4 d4@2 ~@2 | d#4 ~ f#4 ~ a4 b4@2 ~ | e4@2 g4 b4@2 g4 e4@2 | d4 f4 g#4 b4@2 g#4 f4 d4 | f#4@2 a4 f#4 d#4@2 f#4@2 | e4 g#4 b4 d5 c#5 b4 a4 g4'),
 sec('Fence posts', 'xylophone', 'D6 D6 G6 G6 A7 A7 D6 A7', 'a5 d6 a5 f#5 a5@2 ~@2 | ~ a5 g#5 a5 b5 a5 f#5 d5 | b5 d6 b5 g5 b5@2 ~@2 | ~ b5 a#5 b5 d6 b5 g5 d5 | c#6 ~ a5 ~ g5 ~ e5 ~ | g5 g#5 a5 ~ c#5 d5 e5 ~ | f#5 ~ d5 ~ a4 d5 e5 a5 | e5@2 ~@2 c#5 b4 a4 g4', { stop: true }),
 sec('Almost time', 'clarinet flute', 'D6 F#7 Bm7 B7 Em7 A7 D6/Bm7 Em7/A7', 'f#5@3 e5 d5@2 a4@2 | a#4@3 c#5 f#5@2 e5@2 | d5@3 f#5 b5@2 a5@2 | d#5@4 ~ b4 d#5 f#5 | g5@3 f#5 e5@2 b4@2 | g5 ~ e5 ~ c#5 b4 a4@2 | d5 ~ a4 ~ b4 ~ d5 ~ | e5@2 g5@2 c#5 ~ ~@2'),
]
const DELIVERY = [ // a silly race: fast two-step, xylophone, piccolo, tuba, tack piano
 sec('Off we go', 'xylophone', 'G G Am D7 G E7 A7/D7 G', 'd5 g5 a5 d6@2 b5 g5 ~ | b5 g5 d5 g5 b5@2 ~@2 | c6 a5 e5 a5 c6@2 b5 a5 | f#5 a5 c6 a5 f#5 d5 ~ d5 | g5 a5 b5 g5 d6@2 b5@2 | e6 d6 b5 g#5 e5@2 ~@2 | c#6 a5 e5 g5 f#5 a5 c6 a5 | g5 ~ b5 ~ g5 ~ ~ ~'),
 sec('Next house', 'piccolo', 'C C#dim G E7 Am D7 G D7', 'e5 g5 c6 g5 e5 g5 c6 ~ | e5 g5 a#5 g5 e5 g5 a#5 ~ | d5 g5 b5 g5 d5 g5 b5 d6 | e6@2 b5@2 g#5@2 ~@2 | c6 b5 c6 a5 e5@2 a5@2 | f#5 g5 f#5 d5 c5@2 a4@2 | b4 d5 g5 b5 a5 g5 e5 d5 | a5 ~ f#5 ~ d5 ~ ~ ~'),
 sec('Wrong turn', 'clarinet', 'G G7 C Cm G/E7 A7/D7 G D7', 'g4 a4 a#4 b4 d5@2 b4 d5 | f5 e5 d5 b4 g4@2 ~@2 | c5 d5 d#5 e5 g5@2 e5 g5 | d#5 d5 c5 g4 d#5@2 ~@2 | d5 ~ g5 ~ g#5 b5 e5 ~ | c#5 e5 a5 g5 f#5 e5 d5 c5 | b4 d5 g5 d5 b5 ~ g5 ~ | f#5 g5 g#5 a5 a5 ~ ~ ~'),
 sec('Heavy parcel', 'trombone', 'Em B7 Em A7 D Bm A7 D7', 'e4 ~ g4 b4@2 g4 e4 ~ | d#4 ~ f#4 a4@2 f#4 d#4 ~ | e4 g4 b4 e5@2 d5 b4 g4 | c#4@2 e4 a4 g4@2 e4@2 | f#4 ~ a4 d5@2 a4 f#4 ~ | d4 f#4 b4 d5 c#5 b4 a4 f#4 | e4 a4 c#5 e5 g4@2 a4@2 | d5 ~ c5 ~ a4 ~ f#4 ~'),
 sec('Back on route', 'xylophone+piccolo', 'G Em Am D7 G E7 A7/D7 G', 'd6 b5 g5 b5 d6 b5 g5 d5 | e5 g5 b5 e6@2 b5 g5 ~ | a5 c6 e6 c6 a5 e5 a5 c6 | d6 c6 a5 f#5 d5@2 ~@2 | b5 ~ d6 b5 g5 a5 b5 d6 | g#5 b5 e6 b5 g#5 e5 ~ e5 | a5 c#6 e6 c#6 d6 c6 a5 f#5 | g5 ~ d5 ~ g5 ~ ~ ~'),
 sec('Downhill', 'strings', 'C C G7 G7 Dm G7 C C7', 'e5@3 f5 g5@4 | c6@3 b5 a5@2 g5@2 | f5@3 g5 a5@2 f5@2 | d5@6 ~@2 | f5@3 e5 d5@2 a5@2 | g5@3 f5 b4@2 d5@2 | c5 e5 g5 c6@3 g5@2 | a#5@2 g5@2 e5@2 c5@2'),
 sec('No brakes', 'strings+flute', 'F F#dim C A7 D7 G7 C D7', 'a5@3 g5 f5@2 c5@2 | a5@3 f#5 d#5@2 c5@2 | g5@3 e5 c5@2 e5@2 | c#5@2 e5@2 g5@2 a5@2 | f#5 e5 f#5 a5 c6@2 a5@2 | g5 f5 g5 b5 d6@2 b5@2 | c6@2 g5@2 e5@2 g5@2 | f#5 a5 c6 a5 d6@2 ~@2'),
 sec('Doorbell rag', 'piano', 'G G C C#dim G E7 A7 D7', 'b5 d5 g5 b5 ~ d6 b5@2 | b5 d5 g5 b5@2 a5 g5@2 | c6 e5 g5 c6 ~ e6 c6@2 | a#5 e5 g5 a#5@2 g5 e5@2 | d6 g5 b5 d6 ~ b5 g5@2 | e5 g#5 b5 e6@2 d6 b5@2 | c#6 b5 a5 g5@2 e5 c#5@2 | d5 e5 f#5 a5@2 c6 d6@2'),
 sec('Mind the dog', 'bassoon', 'Gm Gm D7 D7 Gm Cm D7 D7', 'g3 ~ a#3 ~ d4 ~ ~ ~ | ~ ~ c#4 d4 ~ c#4 d4 ~ | f#3 ~ a3 ~ c4 ~ ~ ~ | ~ ~ c#4 d4 ~ c#4 d4 ~ | g4 ~ d4 ~ a#3 ~ d4 ~ | d#4 ~ c4 ~ g3 ~ c4 ~ | d4 d#4 e4 f4 f#4 g4 g#4 a4 | a#4 b4 c5 c#5 d5@2 ~@2', { stop: true }),
 sec('Full speed', 'xylophone+clarinet', 'D D Em A7 D B7 E7/A7 D7', 'a4 d5 e5 a5@2 f#5 d5 ~ | f#5 d5 a4 d5 f#5@2 ~@2 | g5 e5 b4 e5 g5@2 f#5 e5 | c#5 e5 g5 e5 c#5 a4 ~ a4 | d5 e5 f#5 d5 a5@2 f#5@2 | b4 d#5 f#5 a5 f#5@2 ~@2 | g#5 b5 d6 b5 c#6 e6 g5 e5 | d5 ~ f#5 ~ a5 ~ c6 ~'),
 sec('Shortcut', 'clarinet piccolo', 'G D7 G G7 C Cm G/E7 A7/D7', 'g5 f#5 g5 a5 b5 a5 b5 c6 | d6 c6 b5 a5 f#5@2 ~@2 | b5 a5 g5 d5 b4 d5 g5 b5 | f5@2 d5@2 b4@2 g4@2 | e5 d#5 e5 g5 c6@2 g5@2 | d#5 d5 d#5 g5 c6@2 g5@2 | d5 g5 b5 d6 b5 g#5 e5 b5 | a5 g5 e5 c#5 d5 f#5 a5 c6'),
 sec('Garden gate', 'flute+clarinet', 'G C G A7 D7 G Am D7', 'b4 d5 g5 ~ d5 g5 b5 ~ | c6 b5 a5 g5 e5@2 ~@2 | d5 g5 b5 ~ g5 b5 d6 ~ | c#6 b5 a5 g5 e5@2 ~@2 | f#5 a5 d6 a5 c6 a5 f#5 a5 | g5 b5 d6 b5 g5@2 d5@2 | c5 e5 a5 c6 b5 a5 e5 c5 | d5@2 f#5@2 a5@2 ~@2'),
 sec('Postage due', 'trombone+bassoon', 'G G C C D7 D7 G G7', 'g3 b3 d4 g4@2 d4 b3 ~ | g4 f#4 g4 a4 b4@2 ~@2 | c4 e4 g4 c5@2 g4 e4 ~ | e4 d#4 e4 g4 c5@2 ~@2 | d4 f#4 a4 c5 ~ a4 f#4 d4 | c5 b4 a4 f#4 d4@2 ~@2 | b3 d4 g4 b4 ~ g4 d4 b3 | g4@2 ~@2 b4 a4 g4 f4'),
 sec('Piano sprint', 'piano', 'C F C G7 C A7 Dm/G7 C', 'e5 c6 g5 e5 c5 e5 g5 c6 | a5 c6 f5 a5 c5@2 ~@2 | g5 e5 c5 e5 g5 c6 e6 c6 | d6 b5 g5 f5 d5@2 ~@2 | c6 ~ g5 c6 e6 ~ c6 g5 | c#6 a5 e5 g5 a5@2 ~@2 | f5 a5 d6 a5 g5 b5 d6 f6 | e6 ~ c6 ~ g5 ~ e5 ~'),
 sec('Over the bridge', 'strings+piccolo', 'F C Dm G F C A7 D7', 'c6@4 a5@4 | g5@6 e5@2 | f5@3 g5 a5@2 d6@2 | b5@6 ~@2 | a5@3 c6 f6@2 c6@2 | e6@3 c6 g5@4 | c#6@2 a5@2 e5@2 g5@2 | f#5@2 a5@2 c6@2 d6@2'),
 sec('Lost cat', 'clarinet bassoon', 'Em Em Am Am D7 D7 G B7', 'e4 ~ g4 ~ b4 ~ a#4 b4 | e5 ~ b4 ~ g4@2 ~@2 | a3 ~ c4 ~ e4 ~ d#4 e4 | a4 ~ e4 ~ c4@2 ~@2 | d5 f#5 a5 c6 a5 f#5 d5 ~ | c5 a4 f#4 a4 d5@2 ~@2 | g3 b3 d4 g4 b4 g4 d4 b3 | d#4 f#4 b4@2 a4 f#4 d#4 b3'),
 sec('Hop the fence', 'xylophone', 'C G7 C A7 D7 G7 C D7', 'c5 e5 g5 ~ c6 ~ g5 ~ | b4 d5 f5 ~ b5 ~ g5 ~ | e5 g5 c6 ~ e6 ~ c6 ~ | c#6 a5 g5 e5 c#5@2 ~@2 | d5 f#5 a5 ~ c6 ~ a5 ~ | b5 g5 f5 d5 b4@2 ~@2 | c5 g5 e5 g5 c6 g5 e6 c6 | d6@2 c6 a5 f#5@2 ~@2'),
 sec('Whole street waving', 'trumpet+clarinet', 'G Em C D7 G Em A7 D7', 'd5@2 g5 b5 d6@2 b5@2 | b5 g5 e5 g5 b5@2 ~@2 | c6@2 b5 a5 g5@2 e5@2 | f#5 a5 d6 c6 a5@2 ~@2 | b5@2 d6 b5 g5@2 d5@2 | e5 g5 b5 e6 d6@2 b5@2 | c#6 e6 c#6 a5 g5 a5 b5 c#6 | d6 ~ c6 ~ a5 ~ f#5 ~'),
 sec('Two at a time', 'xylophone+glockenspiel', 'G D7 G D7 Em B7 C D7', 'g5 ~ d5 ~ g5 b5 d6 ~ | c6 ~ a5 ~ f#5 a5 d5 ~ | b5 ~ g5 ~ d5 g5 b5 ~ | a5 f#5 d5 f#5 a5@2 ~@2 | e5 g5 b5 g5 e6@2 b5@2 | d#6 b5 f#5 b5 a5@2 f#5@2 | e5 g5 c6 e6 d6 c6 g5 e5 | f#5 a5 d6 ~ d6 ~ ~ ~'),
 sec('Last letter', 'xylophone+piccolo', 'G G Am D7 B7 Em A7/D7 G/D7', 'd5 g5 a5 d6 ~ d5 g5 a5 | d6@2 b5@2 g5 ~ d5 ~ | c6 b5 a5 e5 ~ c6 b5 a5 | f#5@2 a5@2 c6@2 ~@2 | b5 a5 f#5 d#5 b5@2 a5@2 | g5 b5 e6 b5 g5@2 e5@2 | c#5 e5 a5 c#6 d6 c6 a5 f#5 | g5 ~ ~ ~ f#5 e5 d5 c5'),
]
const RAID = [ // barbarians at the gate: galloping low strings, war drums and horns. Plain modal chords, no blues notes, so it sounds old
 sec('War horns', 'horn', 'Dm Dm Dm Dm Dm C Dm Am', '~@8 | ~@8 | a3@2 d4@2 e4@2 a4@2 | a4@4 ~@4 | a3@2 d4@2 e4@2 a4@2 | g4@4 e4@4 | f4@2 e4@2 d4@2 c4@2 | e4@6 ~@2'),
 sec('At the gates', 'trumpet+horn', 'Dm Dm Bb C Dm F C Dm', 'd5@2 d5 e5 f5@2 e5 d5 | a5@3 g5 f5@2 ~@2 | d5@2 d5 e5 f5@2 g5 f5 | e5@3 d5 c5@2 ~@2 | d5@2 d5 e5 f5@2 g5 a5 | c6@3 a5 f5@2 ~@2 | g5@2 g5 a5 g5 f5 e5 c5 | d5@6 ~@2'),
 sec('Shield wall', 'strings+recorder', 'Dm C Dm Am Dm C Bb/C Dm', 'd5 e5 f5 g5 a5@2 f5 a5 | g5 f5 e5 d5 c5@2 e5 g5 | a5 g5 f5 e5 d5@2 f5 d5 | e5 d5 c5 b4 a4@2 ~@2 | d5 e5 f5 g5 a5@2 d6 a5 | c6 b5 a5 g5 e5@2 g5 e5 | f5 g5 a5 a#5 g5 a5 a#5 c6 | a5@3 f5 d5@2 ~@2'),
 sec('Hold the wall', 'choir+horn', 'Bb C Dm Dm Bb C F Am', 'd5@4 f5@4 | e5@4 g5@4 | f5@3 e5 d5@4 | a4@6 ~@2 | d5@4 a#5@4 | g5@4 c6@4 | a5@6 g5 f5 | e5@6 ~@2'),
 sec('Drums in the hills', 'recorder+dulcimer', 'Dm Dm Dm Dm Gm Gm Am Am', 'a4 ~ d5 ~ a4 ~ f4 ~ | ~@8 | a4 ~ d5 ~ f5 e5 d5 ~ | ~@8 | a#4 ~ d5 ~ g5 f5 d5 ~ | a#4 d5 g5@2 a5 g5 f5 d5 | c5 ~ e5 ~ a5 g5 e5 ~ | a5@2 e5@2 a5@2 ~@2', { stop: true }),
 sec('Sally forth', 'strings+trumpet', 'Dm F C Gm Dm Bb C Am', 'd5 a4 d5 f5 a5 f5 d5 f5 | c5 a4 c5 f5 a5@2 ~@2 | e5 c5 e5 g5 c6 g5 e5 g5 | a#5 a5 g5 d5 a#4@2 ~@2 | d5 f5 a5 d6 a5 f5 e5 d5 | f5 d5 f5 a#5 d6@2 a#5@2 | c6 a5 g5 e5 c5 e5 g5 c6 | a5@4 e5@2 ~@2'),
 sec('The giant', 'trombone+horn', 'Dm Dm Bb Bb Gm Gm C D', 'd4@4 a4@4 | g4@3 f4 d4@4 | d4@4 a#4@4 | a4@3 g4 f4@4 | g4@4 d5@4 | c5@3 a#4 g4@4 | e4@2 g4@2 c5@4 | f#4@2 a4@2 d5@2 e5 f#5', { half: true }),
 sec('Last stand', 'trumpet+choir', 'Em Em C D Em G D Em', 'e5@2 e5 f#5 g5@2 f#5 e5 | b5@3 a5 g5@2 ~@2 | e5@2 e5 f#5 g5@2 a5 g5 | f#5@3 e5 d5@2 ~@2 | e5@2 e5 f#5 g5@2 a5 b5 | d6@3 b5 g5@2 ~@2 | a5@2 a5 b5 a5 g5 f#5 d5 | e5@6 ~@2', { full: true }),
 sec('They fall back', 'strings+trumpet', 'C D Em G Am Em C Am', 'e5@2 g5@2 c6@2 b5 a5 | a5@2 f#5@2 d5@4 | g5@2 b5@2 e6@2 d6 b5 | d6@3 b5 g5@4 | c6@2 b5 a5 e5@2 a5@2 | b5@2 g5@2 e5@4 | g5 e5 c5 e5 g5@2 e5@2 | e5@2 a4@2 ~@4', { full: true }),
]
const BOSS = [ // the boss fight. Three stages, each a set of sections that loops until the next boss event: arrives (4), calls for help (4), rages (5)
 sec('Shadow over town', 'trombone+horn', 'Dm Dm Bb Bb Gm Gm C Am', 'd4@4 a4@4 | g4@3 f4 d4@4 | d4@4 a#4@4 | a4@3 g4 f4@4 | g4@4 d5@4 | c5@3 a#4 g4@4 | e4@2 g4@2 c5@4 | a4@3 g4 e4@4', { half: true, stage: 'arrive' }),
 sec('Stone feet', 'choir+trombone', 'Dm C Bb Am Dm C Gm Am', 'a4@6 g4 f4 | e4@4 g4@4 | f4@6 d4 f4 | e4@4 c4@4 | a4@3 a#4 a4@2 d5@2 | c5@4 g4@4 | a#4@3 a4 g4@2 d4@2 | e4@6 ~@2', { half: true, stage: 'arrive' }),
 sec('Toll road', 'horn+strings', 'Gm Dm Gm Dm Bb F C Dm', 'g4@3 a4 a#4@4 | a4@3 f4 d4@4 | g4@3 a4 a#4@2 d5@2 | a4@6 ~@2 | d5@3 c5 a#4@2 f4@2 | a4@4 c5@4 | g4@3 e4 c4@2 e4@2 | d4@6 ~@2', { stage: 'arrive' }),
 sec('Look up', 'trumpet+choir', 'Dm F Gm Bb Dm Am Bb C', 'd5@4 a4@4 | c5@4 f5@4 | d5@3 a#4 g4@4 | f5@6 d5@2 | a5@4 f5@4 | e5@3 c5 a4@4 | d5@4 f5@4 | g5@4 e5@4', { half: true, stage: 'arrive' }),
 sec('Here come the helpers', 'strings+trumpet', 'Dm C Bb C Dm F Gm Am', 'd5 f5 a5 f5 d5 f5 a5 d6 | c6 g5 e5 g5 c5@2 ~@2 | a#4 d5 f5 d5 a#5 f5 d5 f5 | g5 e5 c5 e5 g5@2 ~@2 | a5 f5 d5 a4 d5 f5 a5 f5 | c6 a5 f5 c5 f5@2 a5@2 | a#5 g5 d5 g5 a#5 d6 a#5 g5 | a5 e5 c5 e5 a5@2 ~@2', { stage: 'help' }),
 sec('Too many of them', 'recorder+dulcimer', 'Dm Gm C F Bb Gm Am Am', 'a5@2 f5 a5 d6@2 a5 f5 | g5@2 a#5 g5 d5@2 ~@2 | g5@2 e5 g5 c6@2 g5 e5 | f5@2 a5 f5 c5@2 ~@2 | f5@2 d5 f5 a#5@2 f5 d5 | d5@2 g5 a#5 a5@2 g5@2 | e5 a5 c6 a5 e5 c5 a4 c5 | e5@2 a5@2 ~@4', { stage: 'help' }),
 sec('Back to back', 'trumpet+horn', 'Gm Gm Dm Dm C C Am Am', 'g4@2 a#4 d5 g5@2 d5@2 | g5@2 f5 d5 a#4@2 ~@2 | a4@2 d5 f5 a5@2 f5@2 | a5@2 g5 f5 d5@2 ~@2 | c5@2 e5 g5 c6@2 g5@2 | a5@2 g5 e5 c5@2 ~@2 | e5 ~ e5 a5 ~ a5 c6 ~ | a5@4 e5@4', { full: true, stage: 'help' }),
 sec('Swing everything', 'strings+trumpet', 'Dm Bb F C Dm Bb Gm Am', 'd5 d5 a5 a5 f5 f5 d5 d5 | a#4 d5 f5 a#5 f5@2 ~@2 | c5 c5 a5 a5 f5 f5 c5 c5 | e5 g5 c6 g5 e5@2 ~@2 | d6 d6 a5 a5 f5 f5 a5 a5 | a#5 f5 d5 f5 a#5@2 d6@2 | g5 a#5 d6 a#5 g5 d5 g5 a#5 | a5@2 c6@2 e6@2 ~@2', { stage: 'help' }),
 sec('Red mist', 'strings+trumpet', 'Em D C Bm Em D C D', 'b5 g5 e5 g5 b5 g5 e6 b5 | a5 f#5 d5 f#5 a5@2 ~@2 | g5 e5 c5 e5 g5 c6 e6 c6 | d6 b5 f#5 b5 d6@2 ~@2 | e6@2 b5 g5 e5@2 g5 b5 | d6@2 a5 f#5 d5@2 f#5 a5 | c6 b5 a5 g5 e5 g5 c6 e6 | d6@2 a5@2 f#5@2 ~@2', { full: true, stage: 'rage' }),
 sec('Stand together', 'trumpet+choir', 'Em Em C D Em G D Em', 'e5@2 e5 f#5 g5@2 f#5 e5 | b5@3 a5 g5@2 ~@2 | e5@2 e5 f#5 g5@2 a5 g5 | f#5@3 e5 d5@2 ~@2 | e5@2 e5 f#5 g5@2 a5 b5 | d6@3 b5 g5@2 ~@2 | a5@2 a5 b5 a5 g5 f#5 d5 | e5@6 ~@2', { full: true, stage: 'rage' }),
 sec('It is limping', 'recorder+strings', 'Am Em C G Am Em D Bm', 'a5 c6 e6 c6 a5 e5 a5 c6 | b5 g5 e5 g5 b5@2 ~@2 | e5 g5 c6 g5 e5 g5 c6 e6 | d6 b5 g5 b5 d6@2 ~@2 | c6 a5 e5 a5 c6@2 e6@2 | b5@2 e6 b5 g5@2 e5@2 | a5 f#5 d5 f#5 a5 d6 a5 f#5 | b5@2 f#5@2 d5@2 ~@2', { full: true, stage: 'rage' }),
 sec('One more swing', 'choir+trumpet', 'Em G Am C Em G D D', 'e5@4 b5@4 | d6@4 b5@4 | c6@3 b5 a5@4 | g5@6 e5@2 | b5@4 e6@4 | d6@3 b5 g5@4 | f#5@4 a5@4 | d6@4 a5@4', { full: true, stage: 'rage' }),
 sec('Finish it', 'trumpet+horn', 'C D G Em C D Em Em', 'e5@2 e5 g5 c6@2 g5 e5 | f#5@2 f#5 a5 d6@2 a5 f#5 | g5@2 g5 b5 d6@2 b5 g5 | e6@3 b5 g5@2 ~@2 | c6@2 c6 b5 a5 g5 e5 g5 | a5@2 a5 b5 a5 f#5 d5 f#5 | e5 g5 b5 g5 e5 g5 b5 e6 | e6@4 b5@2 ~@2', { full: true, stage: 'rage' }),
]
const PAYDAY = [ // you made quota: quick, bright and bouncy, major chords only
 sec('Count it up', 'xylophone+clarinet', 'G G C G C G/E7 A7/D7 G/D7', 'd5 g5 a5 d6@2 b5 g5@2 | b5 d6 b5 g5 a5@2 ~@2 | e5 g5 c6 e6@2 c6 g5@2 | d6 b5 g5 b5 d6@2 ~@2 | c6 c6 b5 a5 g5 e5 g5 c6 | b5 g5 b5 d6 b5 g#5 e5@2 | a5 c#6 a5 g5 f#5 a5 c6@2 | b5 ~ g5 ~ d5 e5 f#5 ~'),
 sec('Coins on the counter', 'piccolo+glockenspiel', 'C G D7 G C G A7 D7', 'e5 ~ g5 ~ c6 ~ e6 ~ | d6 b5 g5 b5 d6@2 ~@2 | c6 ~ a5 ~ f#5 ~ a5 ~ | b5 g5 d5 g5 b5@2 ~@2 | e6 d6 c6 b5 c6 g5 e5 g5 | d6 c6 b5 a5 b5 g5 d5 g5 | c#6 ~ a5 ~ e5 g5 a5 c#6 | d6@2 d6 d6 d6@2 ~@2'),
 sec('New hat', 'flute+clarinet', 'G C G D7 G C A7 D7', 'b5@3 a5 g5@2 d5@2 | e5 g5 c6 g5 e5@2 ~@2 | d5 g5 b5 d6 b5@2 g5@2 | a5 b5 a5 f#5 d5@2 ~@2 | b5@3 c6 d6@2 b5@2 | c6 e6 d6 c6 g5@2 ~@2 | a5 b5 c#6 a5 e6@2 c#6@2 | d6 c6 a5 f#5 a5@2 d5@2'),
 sec('Ta-da', 'trumpet+xylophone+piccolo', 'G G C C G D7 G G', 'd5 g5 a5 d6 b5 d6 g5 b5 | d6@2 b5 d6 g6@2 ~@2 | e6 c6 g5 c6 e6 c6 g5 e5 | c6@2 d6@2 e6@2 ~@2 | d6 b5 g5 b5 d6 g5 b5 d6 | c6 a5 f#5 a5 c6 d6 e6 f#6 | g6 ~ d6 ~ b5 ~ g5 ~ | g5 ~ g5 g5 g5@2 ~@2', { big: true }),
]
const GM = { clarinet: 'gm_clarinet', flute: 'gm_flute', piccolo: 'gm_piccolo', bassoon: 'gm_bassoon', vibraphone: 'gm_vibraphone', xylophone: 'gm_xylophone', glockenspiel: 'gm_glockenspiel', trombone: 'gm_trombone', strings: 'gm_string_ensemble_1', piano: 'gm_piano', trumpet: 'gm_trumpet', horn: 'gm_french_horn', choir: 'gm_choir_aahs', recorder: 'gm_recorder', dulcimer: 'gm_dulcimer' }
const PC = { C: 0, 'C#': 1, D: 2, E: 4, F: 5, 'F#': 6, G: 7, 'G#': 8, A: 9, Bb: 10, B: 11 }
const QUAL = { '': [0, 4, 7], m: [0, 3, 7], 6: [0, 4, 7, 9], m6: [0, 3, 7, 9], 7: [0, 4, 7, 10], m7: [0, 3, 7, 10], dim: [0, 3, 6, 9] }
const chord = (n) => { const [, r, q] = n.match(/^([A-G][#b]?)(.*)$/), root = PC[r], iv = QUAL[q]
  const low = 36 + root - (root > 7 ? 12 : 0) // bass stays between A1 and G2
  return { iv, low, fifth: low + iv[2] - (low + iv[2] > 45 ? 12 : 0), third: low + iv[1], v: iv.slice(q === '' || q === 'm' ? 0 : 1).map((i) => { let m = 48 + root + i; while (m > 67) m -= 12; while (m < 56) m += 12; return m }).sort((a, b) => a - b) } }
// calls f(first chord, second chord, section, bar number, next chord) for each bar and joins the bars into one long pattern
const bars = (song, f) => { const all = song.flatMap((s) => s.chords.map((c, i) => [c.split('/'), s, i])); return '<' + all.map(([c, s, i], k) => '[' + f(chord(c[0]), chord(c[1] || c[0]), s, i, chord(all[(k + 1) % all.length][0][0])) + ']').join(' ') + '>' }
const block = (c) => '[' + c.v.join(',') + ']'
const melody = (song) => stack(...Object.keys(GM).filter((g) => song.some((s) => s.lead.some((l) => l.split('+').includes(g)))).map((g) =>
  note('<' + song.flatMap((s) => s.tune.map((b, i) => s.lead[Math.floor(i / 2) % s.lead.length].split('+').includes(g) ? '[' + b + ']' : '~')).join(' ') + '>').s(GM[g]).clip(g === 'strings' ? 1 : .88)))
const bass = (song, s, f) => note(bars(song, f)).s(s)

const prep = { bpm: 112, swing: 1 / 3, song: PREP, stems: {
  lead: melody(PREP),
  bass: bass(PREP, 'gm_acoustic_bass', (a, b, s, i, n) => s.stop && i % 2 === 0 ? a.low + ' ~ ~ ~' : a === b ? [a.low, a.third, a.fifth, n.low + (n.low > a.fifth ? -1 : 1)].join(' ') : [a.low, a.fifth, b.low, b.fifth].join(' ')).clip(.85),
  comp: stack(note(bars(PREP, (a, b, s, i) => s.stop && i % 2 === 0 ? block(a) + ' ~ ~ ~' : '~ ' + block(a) + ' ~ ' + block(b))).s('gm_pizzicato_strings').clip(.5).pan(.38),
    note(bars(PREP, (a, b, s, i) => s.lead[0] === 'vibraphone' || s.stop ? '~' : i % 4 === 3 ? '~ ~ ~ [' + (b.v[1] + 12) + ' ' + (b.v[2] + 12) + ']' : i % 2 ? '~ ~ ' + (b.v[0] + 12) + ' ~' : '~')).s('gm_vibraphone').gain(.55).pan(.66)),
  drums: stack(s('[sh sh] [sh ~] [sh sh] [sh ~]').gain('[.5 .3 .7 .3]').pan(.6), s('~ sd ~ sd').gain(.45), s('bd ~ bd ~').gain(.4), s('<~ ~ ~ [~ ~ ~ [~ rim]]>').gain(.5)),
} }
const delivery = { bpm: 156, swing: 0, song: DELIVERY, stems: {
  lead: melody(DELIVERY),
  bass: bass(DELIVERY, 'gm_tuba', (a, b, s, i, n) => s.stop && i < 4 ? a.low + ' ~ ~ ~' : a !== b ? a.low + ' ' + a.fifth + ' ' + b.low + ' ' + b.fifth : i % 4 === 3 ? [a.low, a.fifth, a.third, n.low + (n.low > a.third ? -1 : 1)].join(' ') : a.low + ' ~ ' + a.fifth + ' ~').clip(.6),
  comp: stack(note(bars(DELIVERY, (a, b, s, i) => s.stop && i < 4 ? '~' : '[~ ' + block(a) + ']*2 [~ ' + block(b) + ']*2')).s('gm_piano').clip(.5).gain(.8).pan(.4),
    note(bars(DELIVERY, (a, b, s) => s.lead[0].startsWith('strings') ? a.v.slice(0, 3).map((x) => x + 12).join(' ') + ' ' + (b.v[1] + 12) : '~')).s('gm_pizzicato_strings').gain(.55).clip(.6).pan(.68)),
  drums: stack(s(bars(DELIVERY, (a, b, s, i) => s.stop && i < 4 ? '~' : 'bd ~ bd ~')).gain(.6), s(bars(DELIVERY, (a, b, s, i) => i === 7 ? '[~ sd] [~ sd] sd*4 sd' : s.stop && i < 4 ? '~ ~ [~ rim] rim' : '[~ sd]*4')).gain(.45), s('sh*8').gain('[.5 .3]*4').pan(.62), s(bars(DELIVERY, (a, b, s, i) => i === 0 ? 'cr ~ ~ ~' : i === 3 ? '~ ~ tb*4 ~' : '~')).gain(.35)),
} }
// the hand-off from prep to delivery: four bars that speed up from 112 to 156 bpm, lose the swing and sit on D7, which wants to land on delivery's G
const leadin = { bpm: 112, to: 156, swing: 1 / 3, bars: 4, song: [], stems: {
  lead: stack(note('<[a4@2 d5 e5 a5@2 f#5 d5] [f#5 a5 c6 a5 f#5@2 ~@2] [a4 d5 e5 a5 a4 d5 e5 a5] [d5 e5 f#5 g5 a5 b5 c6 c#6]>').s('gm_clarinet').clip(.85),
    note('<~ ~ [a5 d6 e6 a6 a5 d6 e6 a6] [d6 e6 f#6 g6 a6 b6 c7 c#7]>').s('gm_xylophone').clip(.6).gain(.6).pan(.6)),
  bass: stack(note('<[d2 f#2 a2 f#2] [d2 a2 c3 a2] ~ ~>').s('gm_acoustic_bass').clip(.85), note('<~ ~ [d2 a2 d2 a2] [d2 d2 e2 f#2]>').s('gm_tuba').clip(.6)),
  comp: stack(note('<[~ [d4,f#4,b4] ~ [d4,f#4,b4]] [~ [c4,f#4,a4] ~ [c4,f#4,a4]] ~ ~>').s('gm_pizzicato_strings').clip(.5).pan(.38), note('<~ ~ [~ [c4,f#4,a4]]*4 [~ [c4,f#4,a4]]*4>').s('gm_piano').clip(.5).pan(.4)),
  drums: stack(s('sh*8').gain('[.5 .3]*4').pan(.6), s('<[~ sd ~ sd] [~ sd ~ sd] [~ sd]*4 [[~ sd]*2 sd*4 sd*4]>').gain(.45), s('bd ~ bd ~').gain(.5),
    s('<~ ~ [~ ~ sd*2 sd*2] sd*16>').gain('<.3 .3 .3 [.25 .35 .5 .65]>')),
} }
// the hand-off into the raid: the band drops out and two bars of war drums build up. No tune, so it follows any bar of delivery
const wardrums = { bpm: 156, to: 168, swing: 0, bars: 2, song: [], stems: { drums: stack(
  note('<[36 ~ 36 [~ 36]] [[36 36] [36 36] [40 40 40 40] [43 43 43 43]]>').s('gm_taiko_drum').gain('<[.75 .75 .75 .75] [.7 .78 .88 1]>'),
  note('<[36 ~ 36 ~] [36 36 [36 36] [36 36]]>').s('gm_timpani').gain('<.55 [.5 .6 .75 .9]>'),
  s('<[lt ~ lt ~] [lt lt lt*2 lt*2]>').gain('<.5 [.5 .55 .65 .75]>'),
  s('<~ [~ sd*4 sd*4 sd*4]>').gain('<.3 [.3 .35 .5 .7]>')) } }
// the hand-off out of the raid: two bars that ease off from 168 to 138, find the swing and swap D minor for D7. Bar one leaves room for the quota fanfare
const relief = { bpm: 168, to: 138, swing: 0, swingTo: 1 / 3, bars: 2, song: [], stems: {
  lead: note('<[~ ~ ~ ~ ~ ~ d5 e5] [f#5@2 a5 c6 b5 a5 g5 f#5]>').s('gm_xylophone').clip(.7),
  bass: note('<[d2 ~ a2 ~] [d2 d2 e2 f#2]>').s('gm_tuba').clip(.6),
  comp: stack(note('<[[d4,f#4,a4]@3 ~] ~>').s('gm_french_horn').clip(.8).gain(.7).pan(.6), note('<~ [~ [c4,f#4,a4] ~ [c4,f#4,a4]]>').s('gm_piano').clip(.5).pan(.4)),
  drums: stack(note('<[36 ~ 36 ~] ~>').s('gm_taiko_drum').gain(.6), s('<~ [bd ~ bd ~]>').gain(.6), s('<[~ sd ~ sd] [~ sd sd*2 sd*4]>').gain(.5), s('<~ sh*8>').gain('[.5 .3]*4').pan(.6)) } }
// the hand-off back to prep: two bars that wind down from 138 to 112 over Em7 and A7, which lead home to D
const winddown = { bpm: 138, to: 112, swing: 1 / 3, swingTo: 1 / 3, bars: 2, song: [], stems: {
  lead: note('<[g5@2 e5 d5 b4@2 d5 e5] [c#5@2 e5 g5 e5@2 c#5 a4]>').s('gm_clarinet').clip(.85),
  bass: note('<[e2 g2 b2 g2] [a2 g2 e2 c#2]>').s('gm_acoustic_bass').clip(.85),
  comp: note('<[~ [d4,g4,b4] ~ [d4,g4,b4]] [~ [c#4,g4,a4] ~ [c#4,g4,a4]]>').s('gm_pizzicato_strings').clip(.5).pan(.38),
  drums: stack(s('sh*8').gain('[.5 .3]*4').pan(.6), s('~ sd ~ sd').gain(.45), s('bd ~ bd ~').gain(.4)) } }
// the gallop: long-short-short on each chord's root, with the fifth on beat three and a step into the next bar every other bar
const gallop = (a, b, s, i) => { const R = a.low, f = R + 7, sh = a.iv[1]
  if (s.half) return R + '@3 ' + R + ' ' + R + '@2 ' + f + '@2'
  if (s.stop && i < 4) return i % 2 ? R + ' ~ ' + R + ' ' + R + ' ' + R + ' ~ ' + R + ' ' + R : R + ' ~ ~ ~ ~ ~ ~ ~'
  if (a.low !== b.low) return R + ' ~ ' + R + ' ' + R + ' ' + b.low + ' ~ ' + b.low + ' ' + b.low
  return R + ' ~ ' + R + ' ' + R + ' ' + f + ' ~ ' + (i % 2 ? (R + sh) + ' ' + (R + 2) : R + ' ' + R) }
const fifths = (a) => '[' + (a.low + 12) + ',' + (a.low + 19) + ']' // below the tune
const quiet = (s, i) => s.stop && i < 4 && i % 2 === 0
// a battle is sung low: a section whose tune centres above C5 goes down an octave, so the raid never sits as high as delivery. Same key, so lead-ins and effects still fit
const deep = (s) => { const up = s.tune.join(' ').match(/[a-g]#?\d/g).filter((n) => n.slice(-1) >= '5').length, all = s.tune.join(' ').match(/[a-g]#?\d/g).length
  return up * 2 > all ? { ...s, tune: s.tune.map((t) => t.replace(/([a-g]#?)(\d)/g, (_, n, o) => n + (o - 1))) } : s }
const battle = (SONG) => ({ bpm: 168, swing: 0, song: SONG, stems: {
  lead: melody(SONG),
  bass: stack(bass(SONG, 'gm_contrabass', gallop).clip(.6).gain(.7), note(bars(SONG, (a, b, s, i) => gallop({ ...a, low: a.low + 12 }, { ...b, low: b.low + 12 }, s, i))).s('gm_cello').clip(.6).gain(1).pan(.42)),
  comp: stack(note(bars(SONG, (a, b, s, i) => s.stop ? (i % 2 ? '~' : fifths(a) + ' ~ ~ ~') : s.half ? fifths(a) + ' ~ ~ ~' : i % 2 ? fifths(a) + ' ~ ~ [' + fifths(b) + ' ' + fifths(b) + ']' : fifths(a) + ' ~ ~ ~')).s('gm_french_horn').clip(.6).gain(.8).pan(.66),
    note(bars(SONG, (a, b, s, i) => { const [x, y, z] = a.v; return s.half || s.stop ? '~' : [x, y, z, y, x, y, z, y].join(' ') })).s('gm_dulcimer').gain(.5).pan(.3)),
  drums: stack(
    note(bars(SONG, (a, b, s, i) => i === 7 ? '36 [36 36] [40 40] [43 43 43 43]' : quiet(s, i) ? '36 ~ ~ ~' : s.half ? '36 ~ ~ [~ 36]' : s.stop ? '[36 ~ 40 40] [36 ~ 40 40] [36 36 40 40] 43' : i % 2 ? '36 [~ 36] 36 [40 40]' : '36 ~ [36 36] ~')).s('gm_taiko_drum').gain(.68),
    note(bars(SONG, (a, b, s, i) => s.half ? a.low + ' ~ ' + (a.low + 7) + ' ~' : i % 4 === 3 ? '~ ~ ~ [' + a.low + ' ' + a.low + ']' : i === 0 ? a.low + ' ~ ~ ~' : '~')).s('gm_timpani').gain(.8),
    s(bars(SONG, (a, b, s, i) => quiet(s, i) ? '~' : i === 7 ? '~ sd*2 sd*4 sd*4' : s.half ? '~ ~ sd ~' : s.full ? '~ sd ~ [sd sd]' : '~ sd ~ sd')).gain(.9),
    s(bars(SONG, (a, b, s, i) => quiet(s, i) ? '~' : s.half ? 'lt ~ ~ ~' : 'lt sd lt sd')).gain(.55),
    s(bars(SONG, (a, b, s, i) => s.stop || s.half ? '~' : 'tb*8')).gain('[.7 .42 .58 .42]*2').pan(.62),
    s(bars(SONG, (a, b, s, i) => i === 0 || (s.half && i % 2 === 0) || (s.full && i === 4) ? 'cr ~ ~ ~' : '~')).gain(.7)),
} })
const raid = battle(RAID.map(deep)), boss = battle(BOSS.map(deep))
const payday = { bpm: 138, swing: 1 / 3, song: PAYDAY, stems: {
  lead: melody(PAYDAY),
  bass: bass(PAYDAY, 'gm_tuba', (a, b, s, i, n) => a !== b ? [a.low, a.fifth, b.low, b.fifth].join(' ') : i % 4 === 3 ? [a.low, a.third, a.fifth, n.low + (n.low > a.fifth ? -1 : 1)].join(' ') : a.low + ' ~ ' + a.fifth + ' ~').clip(.55),
  comp: stack(note(bars(PAYDAY, (a, b) => '~ ' + block(a) + ' ~ ' + block(b))).s('gm_piano').clip(.45).gain(.85).pan(.4),
    note(bars(PAYDAY, (a, b) => '[~ ' + a.v[0] + '] [~ ' + a.v[1] + '] [~ ' + b.v[2] + '] [~ ' + b.v[1] + ']')).s('gm_banjo').clip(.5).gain(.6).pan(.62)),
  drums: stack(s('bd ~ bd ~').gain(.6), s('~ sd ~ sd').gain(.55), s('~ cp ~ cp').gain(.4), s('[sh sh]*4').gain('[.5 .3]*4').pan(.6),
    s(bars(PAYDAY, (a, b, s, i) => i === 3 ? '~ ~ rim*2 rim' : i === 7 ? (s.big ? 'cr ~ cr ~' : '~ ~ sd*2 sd*3') : i === 0 ? 'cr ~ ~ ~' : '~')).gain(.4)),
} }
