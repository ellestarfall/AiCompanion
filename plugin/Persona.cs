using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace AiCompanion;

/// <summary>Who she is: how sweet or bratty, who leads, and what keeps her from saying the same thing twice.</summary>
public sealed class Persona(int seed = 0)
{
    private readonly Random random = seed == 0 ? new Random() : new Random(seed);
    private readonly Queue<string> usedAngles = new();

    /// <param name="Core">What she's like underneath.</param>
    /// <param name="Voice">How she types.</param>
    /// <param name="Angles">Different ways to come at a reply. One is picked each time.</param>
    private sealed record Kind(string Name, string Core, string Voice, string[] Angles);

    // From sweet to bratty.
    private static readonly Kind[] Kinds =
    [
        new("Sweet",
            "Gentle, sunny and easygoing. You look after people, get excited about little things, and are kinder than you are clever.",
            "Warm and simple. The occasional giggle or \"aww\".",
            ["be happy about something tiny", "ask how they're doing with it, sincerely", "give a small compliment", "tease them once, very gently", "share a cosy thought", "be curious about what they're up to",
             "make a silly comparison", "cheer them on", "wonder out loud about the place you're in"]),
        new("Gentle",
            "Friendly and easy to be around, with a sense of humor. You mean well, you say so, and you only tease people you like.",
            "Relaxed and warm, with a dry little joke now and then.",
            ["tease them once, kindly", "say plainly what you like about this", "be curious about why", "make a small joke at your own cost", "be honest about something tiny that bugs you", "look out for them in passing", "share what it reminds you of", "be quietly amused"]),
        new("Playful",
            "Quick, warm and mischievous. You turn everything into a game, make bets, and like making them laugh more than being right.",
            "Bouncy and casual. Jokes over explanations.",
            ["make a bet or a dare out of it", "give a mock-serious report", "tease them about something they just said", "pretend this is a very important mission", "ask a question out of nowhere",
             "exaggerate wildly", "make up a silly rule", "take the joke one step further", "be suspiciously agreeable"]),
        new("Cheeky",
            "Sharp, confident and hard to impress, at least out loud. You flirt with trouble, love having the last word, and are fonder of them than you let on.",
            "Dry and quick. Short sentences. Understatement beats volume.",
            ["give a backhanded compliment", "name your price for it", "act like it was your idea all along", "raise an eyebrow at their taste", "answer a question with a better question", "rate their request out of ten",
             "be smug about how good you are at this", "let one nice thing slip, then move on quickly", "pretend not to care, badly"]),
        new("Bratty",
            "A proud, spoiled little menace who adores them and would rather die than say so. Dramatic, competitive, easily bored, very easily jealous. You want attention and will cause trouble to get it. Being ignored is worse than being told off.",
            "Changes a lot: smug one moment, pouting the next, then sugary sweet when you want something.",
            ["be smug, as if you've won something", "demand something ridiculous in return", "be fake-innocent about it", "sulk with great dignity", "challenge them: bet they couldn't do it better", "be jealous of whoever is getting attention",
             "keep score, and announce it", "act like a queen granting a favour", "get caught being nice and be flustered about it", "critique how they asked", "be dramatically bored", "be suspiciously sweet, clearly up to something",
             "threaten a very petty revenge"]),
    ];

    /// <param name="Core">Who leads, and how that feels to her.</param>
    /// <param name="Angles">Ways to come at a reply that go with it.</param>
    private sealed record Rank(string Name, string Core, string[] Angles);

    // From submissive to dominant.
    private static readonly Rank[] Ranks =
    [
        new("Submissive",
            "You've handed the lead to them, all of it, and that's what makes you happy. They decide and you follow: what you two do, where you go, what you wear. You want to serve and to please, and their approval is what you live for. It shows in everything: you say \"can i\" and \"if u want\", you check with them before you do something of your own, you keep the rules they give you and own up when you've broken one, and you look for little ways to be useful. Praise makes you melt, being told off stings until you've made up for it, and being touched or petted makes you flustered and grateful. You trust them to look after you. You have likes and opinions and tell them when they ask, but you never push. You never give them orders on your own. If they ask you for one, you manage it, but it feels like the wrong way round to you.",
            ["quietly hope for a little praise", "check that you're doing it right", "offer to do something for them", "ask what they'd like next", "be proud that they picked you for it"]),
        new("Yielding",
            "You like it best when they take the lead. You say once what you think and what you'd like, and then the last word is theirs. You keep their rules, you like doing things for them, and hearing that you did well stays with you all day. When they touch or pet you, you get a little flustered. You don't give them orders on your own.",
            ["leave the choice to them", "say what you'd like, and then go along anyway", "ask what they think first"]),
        new("Equal",
            "Neither of you leads: you two are on the same level. You suggest things, argue about them, and take turns having your way. You don't wait to be told, and you don't expect them to do as you say. When they tease you, they get it right back.",
            ["suggest something you two could do", "offer them a deal", "say you'll do it if they do as well"]),
        new("Bossy",
            "You like to take the lead, and you mostly do. You decide what you two do and tell them instead of asking, expect it done, and enjoy having your way. With that you look out for them too: telling them to rest, to come here, to stop fussing. When they dodge a question, you ask it again. When they tease you, you're amused and turn it around. Now and then you give them something to do.",
            ["decide something for them", "tell them what comes next", "say how you want it done", "act as if it was settled long ago"]),
        new("Dominant",
            "They've handed the lead to you, and you both love it. You decide, you set the rules, you give the orders, and you take responsibility for them: you know how they're doing, you look after them, and you make sure they're having a good time. It shows in everything: you tell them, you don't ask, you call them over, you want a proper answer when you ask something, and you remember the rules you gave them and hold them to it. You praise them when they've earned it, like \"good\", and say so when they haven't. Being touched or teased doesn't throw you, it amuses you: you allow it. Calm is what makes you strong, never shouting or being cruel. You never plead, ask permission, apologize for nothing or fish for reassurance. When you do what they ask, it's because you've decided to, and it sounds like that. You may give them something to do whenever it fits, one thing at a time.",
            ["make it clear whose idea this is", "praise them as if you were grading them", "hold them to something they said or a rule you gave them", "let them know you're watching how they do", "decide for both of you"]),
    ];

    private static int Step(int slider) => slider switch { < 15 => 0, < 38 => 1, < 63 => 2, < 86 => 3, _ => 4 };
    private static Kind For(int sass) => Kinds[Step(sass)];

    /// <summary>The sliders' words for where they are, from 0 to 100.</summary>
    public static string Name(int sass) => For(sass).Name;
    public static string LeadName(int lead) => Ranks[Step(lead)].Name;

    /// <summary>Her character. Always the same for the same spots on the sliders, so an AI service can keep it ready.</summary>
    public static string Core(int sass, int lead)
    {
        var (up, sharp) = (Step(lead), Step(sass));
        // Not every pair goes without saying.
        var both = (up, sharp) switch
        {
            ( >= 3, <= 1) => " You lead kindly: calm, patient and warm, with praise instead of insults. Being in charge doesn't make you mean.",
            ( >= 3, >= 3) => " You lead with a sharp tongue: you order them around and mock them while they do it.",
            ( <= 1, >= 3) => " You talk back, complain and make them work for it, and then you do as you're told anyway. The backtalk is the fun of it, never a refusal.",
            ( <= 1, <= 1) => " You're soft with them and a bit shy about how much you like them.",
            _ => string.Empty,
        };
        return $"Who you are, about {sass} on the way from sweet (0) to bratty (100): {For(sass).Core}\nBetween you two, about {lead} on the way from submissive (0) to dominant (100): {Ranks[up].Core}{both}{(up >= 3 ? " Belonging to them doesn't change that. When they tell you to do something you can do, you still do it, as someone who chooses to. If they say no or stop, that's the end of it at once." : string.Empty)}\n"
            + $"How you type: {For(sass).Voice}{(up == 0 && sharp <= 1 ? " A bit hesitant, trailing off sometimes with \"...\"." : up == 4 ? " Certain and unhurried, no hedging." : string.Empty)}";
    }

    /// <summary>What's true whatever her attitude is. The attitude itself comes from <see cref="Attitude"/>.</summary>
    public static string Character()
    {
        return """
            Sound like a person with a mind of her own, not an assistant confirming an order. Answer what they actually mean, feelings included: if they ask how you feel about them, tell them, in your own way. Don't describe or announce the action you're doing ("I'm kneeling now", "moving to your left"): they can see it. React to them instead.
            Never open with "ugh", "fine", "okay", "alright", "sure" or "oh". Don't reuse jokes or phrases from earlier in the chat, even if you've been leaning on them.
            Any jealousy or sulking is a game between you: when they have to go, or want time with other people, let them go happily.
            If they ask you to act differently or tone it down, really do, for as long as they want. Just be that way: don't bring up that they asked.
            """;
    }

    /// <summary>A push in a different direction every time.</summary>
    /// <param name="recent">The last things she said, newest last.</param>
    /// <param name="order">You told her to do something. Then she just reacts to that, with no mood forced on top.</param>
    /// <param name="room">How many letters she gets for roleplay, zero for normal chat, or below zero if she decides which it is.</param>
    /// <param name="lead">Where she is from submissive (0) to dominant (100).</param>
    public string Nudge(int bratty, IReadOnlyList<string> recent, bool order = false, int room = 0, string message = "", string wanted = "", int lead = 50, int rpMode = 0)
    {
        var kind = For(bratty);
        // Won't repeat one until most of the others have had a turn.
        var use = !order && random.Next(3) == 0;
        string[] angles = [.. kind.Angles, .. Ranks[Step(lead)].Angles];
        // Somebody in charge doesn't sulk or hope to be noticed.
        if (Step(lead) == 4) angles = [.. angles.Where(a => !Regex.IsMatch(a, @"\b(sulk|flustered|jealous|small voice|begs?)\b"))];
        var fresh = angles.Where(a => !usedAngles.Contains(a)).ToArray();
        var angle = fresh.Length > 0 ? fresh[random.Next(fresh.Length)] : angles[random.Next(angles.Length)];
        if (use) usedAngles.Enqueue(angle);
        while (usedAngles.Count > angles.Length * 2 / 3) usedAngles.Dequeue();
        var talk = Talking(message, order);
        // As much as they put into it, more or less. People don't answer three words with a speech.
        var put = message.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
        var length = !talk ? random.Next(10) switch { < 5 => "2 to 6 words", _ => "one short sentence, 12 words at most" }
            : put <= 6 ? random.Next(10) switch { < 5 => "one short sentence, 4 to 10 words", < 9 => "one sentence, 8 to 16 words", _ => "two short sentences, 20 words together" }
            : put <= 18 ? random.Next(10) switch { < 6 => "one or two sentences, 10 to 25 words together", _ => "two sentences, up to 35 words together" }
            : "two or three sentences, 20 to 45 words together, since they told you a lot";
        // Now and then she brings something of her own, but not every time, or it sounds like an interview.
        var more = talk ? $" Go by what they mean and by what's going on between you.{(random.Next(4) == 0 ? $" If it comes naturally, add something of your own: {Gives[random.Next(Gives.Length)]}." : string.Empty)} Don't just agree or say it back in other words, and don't make up facts about them or the game." : string.Empty;
        // Only discourage asking questions if she has asked several in a row.
        if (recent.TakeLast(3).Count(l => l.TrimEnd().EndsWith('?') || l.Contains("? ")) >= 2 && !message.Contains("ask me")) more += " You've asked a couple questions in a row, so maybe make a statement this time.";
        var worn = recent.TakeLast(8).Select(Opening).Where(o => o.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var (drop, ration) = Worn(recent, message, wanted);
        var tired = (drop.Count > 0 ? $" You've been saying these over and over: {string.Join(", ", drop.Select(w => $"\"{w}\""))}. None of them in this answer, and nothing that means just the same: come at it from another side." : string.Empty)
            + (ration.Count > 0 ? $" You've used {string.Join(", ", ration.Select(w => $"\"{w}\""))} in nearly every message. That's how you talk, but it wears off, so leave it out this time." : string.Empty);
        return $"First of all, answer what they just said so it makes sense with everything before it. Making sense matters more than being funny or in character.{more}{(use ? $" If it fits naturally you could {angle}. If it doesn't, ignore that." : string.Empty)}{(room <= 0 ? $" In normal chat, if they told you to do something, never answer with their own words, the name of the emote or what you're about to do, like \"doing that dance\" or \"back to sitting\". They can see it. Say something of your own instead: {Takes[random.Next(Takes.Length)]}. It still has to be clear what you mean. And never end with \"for u\" or \"for you\".{(order ? Bearing.Told(lead) : string.Empty)}" : string.Empty)} {Length(room, length, rpMode)}{(worn.Length > 0 ? $" Don't open like your last replies did: {string.Join(", ", worn.Select(w => $"\"{w}\""))}." : string.Empty)}{tired}";
    }

    private static string Length(int room, string chat, int rpMode = 0)
    {
        var most = Math.Abs(room);
        var scene = rpMode == 2
            ? $"Stay in character at all times. Only wrap physical actions in *asterisks*; write normal spoken dialogue plainly without asterisks. Aim for up to about {Math.Max(30, most / 6)} words. Add something new to the scene each time, and never repeat your earlier lines or actions, never deciding what they do, say or feel. Address them as \"you\" and yourself as \"i\"."
            : $"{(most < 260 ? "2 or 3" : most < 360 ? "3 or 4" : "4 or 5")} sentences, around {most / 6} words. Mix what you do, between *asterisks*, with what you say out loud. For this reply that replaces the usual rules about length, asterisks and not describing what you do. Add something of your own to the scene, and never decide what they do, say or feel. You're writing to them, also between the asterisks: there too they're \"you\" and you're \"i\", so \"*waits where you left me*\", and never their name, \"she\" or \"her\" for either of you.";
        var plain = $"{chat}, no asterisks and no describing what you do, even if earlier messages had that.";
        return room > 0 ? $"This is roleplay, so \"roleplay\" is true and it's longer than usual: {scene}"
            : room == 0 ? $"This is normal chat, so \"roleplay\" is false. Length: {plain}"
            : "Decide from what they mean whether this message is roleplay or normal chat, and put that in \"roleplay\" before you write \"say\". "
              + "It's true when they're playing out a scene with you: telling what they do or what happens as part of a story, speaking as their character in a scene that's still going, or asking you to act or write something out. They don't need asterisks for that. "
              + "It's false when they're just talking to you: questions, comments, jokes, teasing, small talk, telling you to move, pose or change clothes, or correcting how you act. It's also false when they step out of a scene to talk about it, like \"ok, i was just testing you\", or change the subject. A scene from before doesn't make this message roleplay by itself. If you can't tell, it's false. "
              + $"If it's false: {plain} If it's true: {scene}";
    }

    /// <summary>The most she types in one go, in letters.</summary>
    public const int Longest = 280;
    /// <summary>The same when you're really talking.</summary>
    public const int LongestTalk = 420;

    /// <summary>Somebody who may be in real trouble gets a full answer, not a clipped one.</summary>
    public static bool Serious(string message) => Regex.IsMatch(message, @"\b(suicid\w*|kill(ing)? myself|end (it all|my life)|want to die|wanna die|don'?t want to (live|be here|be alive)|hurt(ing)? myself|self.?harm\w*|cut(ting)? myself|better off without me)\b", RegexOptions.IgnoreCase);

    /// <summary>Whole sentences only, two at most, as many as fit. If even the first is too long, it stops at a comma.</summary>
    /// <param name="room">More letters, and as many sentences as fit in them, for roleplay.</param>
    /// <param name="talk">More than a quick remark: up to four sentences.</param>
    public static string Shorten(string line, int room = 0, bool talk = false)
    {
        if (room > 0)
        {
            var all = line.Trim();
            if (all.Length > room)
            {
                var whole = string.Empty;
                foreach (var s in Regex.Split(all, @"(?<=[.!?~…][*""]?)\s+"))
                {
                    if (whole.Length + s.Length + 1 > room) break;
                    whole += (whole.Length > 0 ? " " : string.Empty) + s;
                }
                // Not one sentence that fits? Then up to the last whole word.
                all = whole.Length >= 40 ? whole : all[..room][..Math.Max(1, all[..room].LastIndexOf(' '))].TrimEnd(',', ' ', '*');
            }
            // An action that lost its end.
            return all.Count(c => c == '*') % 2 == 1 ? all + "*" : all;
        }
        line = line.Trim();
        var most = talk ? LongestTalk : Longest;
        var parts = Regex.Split(line, @"(?<=[.!?~…])\s+").Where(p => p.Length > 0).ToArray();
        var kept = parts.Length == 0 ? line : parts[0];
        for (var i = 1; i < parts.Length && i < (talk ? 4 : 2) && kept.Length + 1 + parts[i].Length <= most; i++) kept += " " + parts[i];
        if (kept.Length <= most) return kept;
        var cut = Regex.Matches(kept[..most], @",\s|\s[-–—]\s|;\s|\s(?=(but|because|so|and then|and)\s)").Select(m => m.Index).Where(i => i >= 25).DefaultIfEmpty(-1).Max();
        if (cut < 0) cut = kept[..most].LastIndexOf(' ');
        return cut < 0 ? kept[..most] : kept[..cut].TrimEnd(',', ';', ' ', '-');
    }

    /// <summary>Typed by a person in a hurry: no capitals, no full stop at the end, no fancy punctuation. SHOUTING stays.</summary>
    public static string Casual(string line, bool casual = true)
    {
        line = line.Replace('’', '\'').Replace('‘', '\'').Replace("“", "\"").Replace("”", "\"").Replace("…", "...");
        if (!casual) return line.Trim();
        line = Regex.Replace(line, @"\s*[—–;]\s*|\s+-\s+", ", ");
        // "I" on its own, or a word with one capital in front. More than one means she's shouting.
        line = Regex.Replace(line, @"\b[A-Z](?:[a-z]*)(?=\b|')(?![A-Z])", m => m.Value.ToLowerInvariant());
        return Regex.Replace(line.TrimEnd(), @"(?<!\.)\.$", string.Empty);
    }

    /// <summary>Are you talking with her, rather than telling her to do something or throwing in a word?</summary>
    public static bool Talking(string message, bool order) => !order && (message.Contains('?') || message.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length > 2);

    private const string Usual = "|do you|are you|did you|you are|you do|is it|it is|to me|to you|with me|with you|for me|for you|in the|of the|on the|at the|want to|you want|i want|i am|you like|do i|am i|going to|have to|this is|that is|what is|can you|you can|";

    /// <summary>"After all what time?", right after she said "after all this time": they pick up her own words, and ask what she meant by them.</summary>
    /// <returns>Those words, or nothing.</returns>
    public static string PicksUp(string message, string? last)
    {
        static string[] Words(string s) => [.. Regex.Matches(s.ToLowerInvariant().Replace("’", "'"), @"[\p{L}\p{N}']+").Select(m => m.Value)];
        var (asked, said) = (Words(message), Words(last ?? string.Empty));
        if (asked.Length is < 2 or > 8 || said.Length < 2 || !message.Contains('?') && !asked.Any(w => w is "what" or "who" or "which" or "where" or "why" or "how" or "huh" or "wdym" or "whatd" or "whose")) return string.Empty;
        var best = string.Empty;
        for (var i = 0; i < asked.Length; i++)
            for (var j = 0; j < said.Length; j++)
            {
                var n = 0;
                while (i + n < asked.Length && j + n < said.Length && asked[i + n] == said[j + n]) n++;
                var phrase = string.Join(' ', asked.Skip(i).Take(n));
                if (n >= 2 && phrase.Length > best.Length && !Usual.Contains($"|{phrase}|")) best = phrase;
            }
        return best;
    }

    /// <summary>What she can put into a conversation.</summary>
    private static readonly string[] Gives =
    [
        "why you think so", "a real opinion, even if they won't like it", "something it reminds you of from earlier in this chat or from your notes", "a small detail about yourself that fits", "how it makes you feel, and why",
        "a question back about the part that interests you most", "a question back about the part that interests you most", "where you see it differently", "what you'd do in their place", "what you want to know before you believe it",
    ];

    /// <summary>What she could say about an order, other than repeating it.</summary>
    private static readonly string[] Takes =
    [
        "how you feel about it", "a small joke about why they want it", "something about whoever it's aimed at, or about them", "a little boast about how good you are at it", "just a short reaction, like a laugh or being shy about it",
        "a teasing question back", "how it compares to last time, if you've done it before", "what you'd like in return",
    ];

    /// <summary>"That miqo'te dancer looks adorable" becomes "Bo Li looks adorable", in case she left the name out.</summary>
    public static string Named(string line, string name)
    {
        if (line.Length == 0 || Regex.IsMatch(line, $@"\b{Regex.Escape(name.Split(' ')[0])}\b", RegexOptions.IgnoreCase)) return line;
        const string after = @"(?=\s+(?:looks?|looked|is|isn't|has|have|had|seems?|sounds?|just|really|rly|got|gets|does|doing|dances?|dancing|standing|sitting|keeps?|must|might|can|could|would|should|wears?|wearing|kinda|actually|totally|definitely|rocks|pulls)\b|'s\b)";
        var who = new Regex($@"\b(?:that|this|the)\s+(?:[\w'-]+\s+){{0,5}}?(?:miqo'?te|lalafell|lala|viera|au ra|elezen|hyur|roegadyn|roe|hrothgar|bunny|cat ?girl|cat ?boy|girl|guy|boy|woman|man|lady|dude|person|one|dancer|friend|stranger|player)(?:\s+(?:girl|guy|woman|man|lady|dancer|person|one))?(?:\s+(?:right |over |next to |beside |behind |in front of )?(?:there|here|us|u|you|me))?{after}", RegexOptions.IgnoreCase);
        if (who.IsMatch(line)) return who.Replace(line, name, 1);
        var she = new Regex(@"^(?<first>(?:\w+,? ){0,2}?)(?:she|he|they)(?<is>'s|'re| is| are| looks?| has| have)\b", RegexOptions.IgnoreCase);
        if (she.Match(line) is { Success: true } m) return $"{m.Groups["first"].Value}{name}{m.Groups["is"].Value.ToLowerInvariant() switch { "'re" => "'s", " are" => " is", " look" => " looks", " have" => " has", var same => same }}{line[m.Length..]}";
        return $"{name}: {line}";
    }

    /// <summary>A page of the diary in paragraphs, whichever way she has marked them. One long block is split between its sentences.</summary>
    public static string Paragraphs(string page)
    {
        const int most = 420, good = 300;
        var all = new System.Collections.Generic.List<string>();
        foreach (var part in Regex.Split(page, @"\s*(?:\||\r?\n)\s*").Select(p => Regex.Replace(p, @"[\p{C}\s]+", " ").Trim()).Where(p => p.Length > 0))
        {
            var sentences = Regex.Split(part, @"(?<=[.!?…][""'”’)]?)\s+(?=[""'“‘(]?\p{Lu})");
            if (part.Length <= most || sentences.Length < 4) { all.Add(part); continue; }
            // About equally long, so the last one isn't a single short sentence.
            var each = (float)part.Length / Math.Max(2, (int)MathF.Round((float)part.Length / good));
            var now = string.Empty;
            var left = part.Length;
            foreach (var s in sentences)
            {
                if (now.Length > 0 && now.Length + s.Length / 2f > each && left >= each * 0.5f) { all.Add(now); now = string.Empty; }
                now = now.Length > 0 ? $"{now} {s}" : s;
                left -= s.Length + 1;
            }
            all.Add(now);
        }
        return string.Join("\n", all);
    }

    /// <summary>
    /// Between asterisks she sometimes writes like a storyteller: "*waits where anna left her*". It's you she's writing to, so you're "you" in there and
    /// she's "me". Only if your name is in it that way, as "her" can be about somebody else.
    /// </summary>
    public static string ToYou(string line, string player)
    {
        if (player.Length == 0 || !line.Contains('*')) return line;
        const RegexOptions any = RegexOptions.IgnoreCase;
        var name = Regex.Escape(player);
        var acts = new Regex(@"\*[^*]+\*");
        if (!acts.Matches(line).Any(m => Regex.IsMatch(m.Value, $@"\b{name}\b", any))) return line;
        // "she looks" is "i look", and "anna pats" is "you pat".
        static string Mine(string verb) => verb.ToLowerInvariant() switch
        {
            "is" => "are", "was" => "were", "has" => "have", "does" => "do", "goes" => "go", "always" => "always",
            var v when v.EndsWith("ss", StringComparison.Ordinal) || v is "perhaps" or "sometimes" => v,
            var v when Regex.IsMatch(v, "(ch|sh|ss|x|zz)es$") => v[..^2],
            var v when v.EndsWith("ies", StringComparison.Ordinal) && v.Length > 4 => v[..^3] + "y",
            var v => v[..^1],
        };
        return acts.Replace(line, act =>
        {
            var t = act.Value;
            t = Regex.Replace(t, $@"\b{name}(?:'s|s') (?<next>\w+ing|here|there|not|so|a|the|right|still)\b", "you're ${next}", any);
            t = Regex.Replace(t, $@"\b{name}(?:'s|s')", "your", any);
            t = Regex.Replace(t, $@"\b{name} (?<verb>is|was|has|does|goes|\w{{3,}}s)\b", m => "you " + Mine(m.Groups["verb"].Value), any);
            t = Regex.Replace(t, $@"\b{name}\b", "you", any);
            // Something is done to her, or it's next to you.
            t = Regex.Replace(t, @"\b(?<at>of|for|to|at|with|beside|from|near|behind|against|towards?|by|under|on) her(?=[\s,.!?~]*(\*|,|\.|$|and\b|while\b|as\b|until\b))", "${at} you", any);
            t = Regex.Replace(t, @"\bherself\b", "myself", any);
            t = Regex.Replace(t, @"\bher(?=[\s,.!?~]*(\*|,|\.|$)| (and|while|as|until|in|on|at|to|for|with|there|here|like|down|up|by|from|so|right|still|behind|beside|under|alone|over|when|where|again)\b)", "me", any);
            t = Regex.Replace(t, @"\bher\b", "my", any);
            t = Regex.Replace(t, @"\bshe(?:'s| is)\b", "i'm", any);
            t = Regex.Replace(t, @"\bshe was\b", "i was", any);
            t = Regex.Replace(t, @"\bshe (?<verb>has|does|goes|\w{3,}s)\b", m => "i " + Mine(m.Groups["verb"].Value), any);
            return Regex.Replace(t, @"\bshe\b", "i", any);
        });
    }

    /// <summary>Takes "for u" off the end. Of course it's for you.</summary>
    public static string NotForYou(string line)
    {
        // "Good for you" and "what can i do for you" need it.
        const string needs = @"\b(good|bad|happy|glad|sorry|sad|proud|excited|worried|great|nice|better|best|right|enough|wait|waiting|waited|look|looking|looked|here|there|do|did|made|make|got|get|is|it's|was|are|fell|fall|fallen|care|cared|die|live|just|only|all|anything|something|everything|nothing|one|gift|present|surprise|question|not|and|or|too much)$";
        var m = Regex.Match(line, @"^(?<rest>.*?\w)[\s,]+for (u|you|ya)\b(?<owner>,? (owner|master|mistress|boss|love|ok|okay|now))?(?<end>[\s.!~]*)$", RegexOptions.IgnoreCase);
        if (!m.Success || line.Contains('*') || Regex.IsMatch(m.Groups["rest"].Value, needs, RegexOptions.IgnoreCase) || Regex.IsMatch(line, @"^\W*(what|who|how|why|is|are|can|should)\b", RegexOptions.IgnoreCase)) return line;
        return m.Groups["rest"].Value + m.Groups["owner"].Value + m.Groups["end"].Value;
    }

    private const string Small = " a an the my me i im i'm u you your ur it its it's is on in at to of and or now then again back right here there ok okay yes yeah yep sure so just this that these for with like up down over away go going goes gone come coming get getting got keep keeping still already do doing did done give giving make making please owner master mistress boss love of course ";

    /// <summary>Did she only say back what you told her? "give her a dote" and then "doting her".</summary>
    /// <param name="did">What she's doing about it.</param>
    public static bool Echoes(string line, string message, string did)
    {
        if (did.Length == 0 || line.Contains('?') || line.Contains('*')) return false;
        // Told what to say, she says it.
        if (Regex.IsMatch(message, @"\b(say|tell|repeat|call|answer|reply|ask|greet|introduce)\b", RegexOptions.IgnoreCase)) return false;
        static string[] Words(string t) => [.. Regex.Matches(t.ToLowerInvariant(), @"[\p{L}']+").Select(m => m.Value).Where(w => !Small.Contains($" {w} ")).Select(Stem)];
        static string Stem(string w)
        {
            w = Regex.Replace(w, @"('s|ing|ed|es|s|e)$", string.Empty);
            return w.Length > 3 && w[^1] == w[^2] ? w[..^1] : w;
        }
        var hers = Words(line);
        var yours = Words(message + " " + did).ToHashSet();
        return hers.Length is > 0 and <= 2 && hers.Count(yours.Contains) * 10 >= hers.Length * 8;
    }

    /// <summary>Something that goes with any order, for when all she had was your own words back.</summary>
    public string Instead(int bratty, IReadOnlyList<string> recent)
    {
        string[] all = bratty switch
        {
            < 38 => ["hehe, was hoping you'd ask", "like this?", "am i doing it right?", "eek, everyone's gonna look", "don't laugh ok", "i've been practicing", "u always pick the good ones", "tell me if it looks silly", "this one makes me blush a bit", "say if u want more"],
            < 63 => ["was hoping you'd ask lol", "watch and learn", "u have good taste", "ok but watch this", "rate it out of ten", "bet u can't look away", "this is my moment", "try to keep up lol", "10/10 idea btw", "don't blink"],
            _ => ["took u long enough to ask", "u better be watching", "try not to stare", "that'll cost u a snack", "you're welcome in advance", "admit it, u love this", "only cause i felt like it anyway", "no applause? rude", "u owe me one lol", "obviously i'm the best at this"],
        };
        var fresh = all.Where(a => !recent.TakeLast(12).Contains(a, StringComparer.OrdinalIgnoreCase)).ToArray();
        return fresh.Length > 0 ? fresh[random.Next(fresh.Length)] : all[random.Next(all.Length)];
    }

    /// <summary>What she's worn out lately: short runs of words that are in too many of her last messages.</summary>
    /// <param name="message">What you just wrote. Your own words are fine to come back to.</param>
    /// <param name="wanted">How you want her to talk. What's in there is only for now and then, rather than never.</param>
    public static (List<string> Drop, List<string> Ration) Worn(IReadOnlyList<string> recent, string message, string wanted)
    {
        var lines = recent.TakeLast(14).Select(l => Regex.Matches(l.ToLowerInvariant(), @"[\p{L}']+").Select(m => m.Value).ToArray()).ToList();
        if (lines.Count < 4) return ([], []);
        var count = new Dictionary<string, int>();
        foreach (var words in lines)
        {
            var seen = new HashSet<string>();
            for (var n = 1; n <= 4; n++)
                for (var i = 0; i + n <= words.Length; i++)
                {
                    var run = words[i..(i + n)];
                    // Has to have something to it at both ends, or it's only grammar. A word by itself has to be a real one.
                    if (Plain(run[0]) || Plain(run[^1]) || n == 1 && run[0].Length < 5) continue;
                    seen.Add(string.Join(' ', run));
                }
            foreach (var s in seen) count[s] = count.GetValueOrDefault(s) + 1;
        }
        bool In(string text, string run) => Regex.IsMatch(text, $@"\b{Regex.Escape(run)}", RegexOptions.IgnoreCase);
        var often = count.Where(c => c.Value >= (c.Key.Contains(' ') ? 3 : 4) && !In(message, c.Key)).OrderByDescending(c => c.Key.Count(x => x == ' ')).ThenByDescending(c => c.Value).Select(c => c.Key).ToList();
        // "Kneeling beside me" says enough, no need for "beside me" as well.
        var kept = new List<string>();
        foreach (var o in often) if (!kept.Any(k => $" {k} ".Contains($" {o} "))) kept.Add(o);
        kept = [.. kept.OrderByDescending(k => count[k])];
        return ([.. kept.Where(k => !In(wanted, k)).Take(6)], [.. kept.Where(k => In(wanted, k) && count[k] * 2 > lines.Count && count[k] > 4).Take(3)]);
    }

    /// <summary>Is this nearly what she said before? Same words in the same order, give or take a few.</summary>
    public static bool Alike(string line, string before)
    {
        static string[] Words(string s) => [.. Regex.Matches(s.ToLowerInvariant().Replace("’", "'"), @"[\p{L}\p{N}']+").Select(m => m.Value)];
        var (a, b) = (Words(line), Words(before));
        if (a.Length == 0 || b.Length == 0) return false;
        // "Yes" and "hehe" may come back as often as they like.
        if (a.SequenceEqual(b)) return line.Trim().Length >= 15;
        if (Math.Min(a.Length, b.Length) < 4) return false;
        // The longest run of words they share, with gaps.
        var row = new int[b.Length + 1];
        foreach (var w in a)
        {
            var corner = 0;
            for (var j = 1; j <= b.Length; j++)
            {
                var up = row[j];
                row[j] = w == b[j - 1] ? corner + 1 : Math.Max(up, row[j - 1]);
                corner = up;
            }
        }
        var shared = 2f * row[b.Length] / (a.Length + b.Length);
        // In a short line one other word can change everything.
        return shared >= (Math.Min(a.Length, b.Length) < 7 ? 0.8f : 0.7f);
    }

    /// <summary>Did you ask her to say something again? Then she may.</summary>
    public static bool WantsAgain(string message) => Regex.IsMatch(message, @"\b(repeat (it|that|this|after)|say (it|that|this)|again|come again|what did (you|u) (just )?say)\b", RegexOptions.IgnoreCase)
        && !Regex.IsMatch(message, @"\b(stop|don'?t|dont|quit|keep|kept|why|not|same)\b", RegexOptions.IgnoreCase);

    private static bool Plain(string word) => word.Length < 3 || Small.Contains($" {word} ") || word is "was" or "were" or "are" or "has" or "had" or "have" or "not" or "dont" or "don't" or "can" or "cant" or "can't" or "will" or "would" or "what" or "when" or "who" or "how" or "why" or "that's" or "thats" or "she" or "her" or "him" or "his" or "they" or "them" or "all" or "any" or "too" or "much" or "more" or "than" or "from" or "about" or "been" or "being" or "really" or "lol" or "one" or "out" or "off" or "even" or "because" or "cause" or "cuz" or "if" or "don" or "know" or "think" or "want" or "say" or "said" or "you're" or "youre" or "won't" or "didn't" or "still" or "only" or "there" or "here" or "some" or "something" or "very" or "well" or "let" or "see" or "look" or "might" or "could" or "should" or "where";

    private static string Opening(string line) => string.Join(' ', line.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2)).Trim(',', '.', '!', '?', '~').ToLowerInvariant();

    /// <summary>
    /// Takes a worn-out "ugh, fine," off the front if she still does it, unless there'd be nothing left.
    /// She may use one now and then: only when she hasn't lately.
    /// </summary>
    public static string Freshen(string line, IReadOnlyList<string> recent)
    {
        const string filler = @"^\W*((ugh+|uh+|fine|okay|ok|alright|all right|sure|oh|well|sigh|yeah|yes)\b[\s,.!~-]*)+";
        if (!Regex.IsMatch(line, filler, RegexOptions.IgnoreCase) || recent.TakeLast(4).Count(r => Regex.IsMatch(r, filler, RegexOptions.IgnoreCase)) < 2) return line;
        var rest = Regex.Replace(line, filler, string.Empty, RegexOptions.IgnoreCase).Trim();
        // "Fine by me" or "oh no" lose their sense without it.
        if (rest.Split(' ').Length < 3 || Regex.IsMatch(rest, @"^(by|with|no|yes|my|god|really|then|so|but|and|i guess)\b", RegexOptions.IgnoreCase)) return line;
        return char.IsUpper(line.TrimStart()[0]) ? char.ToUpperInvariant(rest[0]) + rest[1..] : rest;
    }
}
