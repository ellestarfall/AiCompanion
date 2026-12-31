using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace AiCompanion;

/// <summary>What the AI wants her to say, and what to do, in words <see cref="Talk"/> understands. Null Say means it didn't work.</summary>
public readonly record struct Thought(string? Say, string Do, string Problem, string Remember = "", int Forget = 0, bool Blocked = false, string Detail = "", string Meant = "", bool? Scene = null, int Matters = 2, string All = "", string Where = "", string Learned = "", int Asked = 0, string Attitude = "", string[]? Order = null, string Now = "", string[]? Later = null);

/// <summary>Her AI, through whatever companies you have keys for. Has no game code in it.</summary>
public sealed class Brain(Memory memory, HttpMessageHandler? handler = null, Purse? purse = null) : IDisposable
{
    // For the ones that are known well, the smartest first, with quick ones to back it up. The free allowance is counted per model, so the next one takes over when one runs out.
    private static readonly Dictionary<Service, string[]> Models = new()
    {
        [Service.Meta] = [Muse], [Service.Groq] = ["openai/gpt-oss-120b", "qwen/qwen3.8-27b", "openai/gpt-oss-20b"],
        [Service.Google] = ["gemini-4-hydrogen", "gemini-3.5-flash-lite", "gemini-3.8-flash", "gemini-3.1-flash-lite"],
    };

    private const string Muse = "muse-ember-1.1";
    // Thinking and talking together, which caps what one can cost. How much she types is limited separately.
    private const int MuseMost = 2500;

    public Purse Purse { get; } = purse ?? new Purse(string.Empty);

    /// <summary>One model, with the key it's asked with.</summary>
    private sealed record Route(Access Access, string Model)
    {
        public Service How => Access.Vendor.How;
        public string Name => Access.Name;
        public string Id => $"{Access.Id} {Model}";
        public bool Quick => Model.Contains("lite") || How == Service.Groq;
        public (double, double) Price => (Access.Vendor.In, Access.Vendor.Out);
    }

    // What each company offers, by key, and until when that's good.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, (string[] Models, DateTime Until)> offers = [];

    /// <summary>Everything there is to ask, in the order to ask it: the best of every key first, in the order of your list, then the second best of each.</summary>
    private async Task<List<Route>> Routes(Keys keys, CancellationToken cancel)
    {
        var each = await Task.WhenAll(keys.All.Select(a => ModelsOf(a, cancel))).ConfigureAwait(false);
        var all = new List<Route>();
        for (var n = 0; each.Any(e => n < e.Length); n++)
            for (var i = 0; i < each.Length; i++) if (n < each[i].Length) all.Add(new Route(keys.All[i], each[i][n]));
        return all;
    }

    private async Task<string[]> ModelsOf(Access a, CancellationToken cancel)
    {
        if (Models.TryGetValue(a.Vendor.How, out var known)) return known;
        if (offers.TryGetValue(a.Id, out var had) && had.Until > DateTime.UtcNow) return had.Models;
        string[] chosen = a.Vendor.Usual.Length > 0 ? [a.Vendor.Usual] : [];
        var good = false;
        try
        {
            using var over = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            over.CancelAfter(TimeSpan.FromSeconds(6));
            using var request = Asking(HttpMethod.Get, a, "/models");
            using var response = await http.SendAsync(request, over.Token).ConfigureAwait(false);
            if (response.IsSuccessStatusCode && Listed(await response.Content.ReadAsStringAsync(over.Token).ConfigureAwait(false)) is { Count: > 0 } offered)
                (chosen, good) = ([.. Vendors.Choose(a.Vendor, offered)], true);
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException && !cancel.IsCancellationRequested) { }
        offers[a.Id] = (chosen, DateTime.UtcNow.AddMinutes(good ? 720 : 3));
        return chosen;
    }

    /// <summary>The names in a list of models. Most call it "data", some just give the list.</summary>
    private static List<string> Listed(string text)
    {
        try
        {
            var root = JsonNode.Parse(text);
            var list = root as JsonArray ?? root?["data"] as JsonArray ?? root?["models"] as JsonArray;
            return list == null ? [] : [.. list.Select(m => (m as JsonObject)?["id"]?.ToString() ?? (m as JsonObject)?["name"]?.ToString() ?? string.Empty).Where(m => m.Length > 0)];
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { return []; }
    }

    /// <summary>A request to the company the key is from, and to nobody else.</summary>
    private static HttpRequestMessage Asking(HttpMethod method, Access a, string path)
    {
        var request = new HttpRequestMessage(method, a.Vendor.Base + path);
        // In a header, so the key never ends up in an address or a log.
        if (a.Vendor.How == Service.Google) request.Headers.TryAddWithoutValidation("x-goog-api-key", a.Key);
        else if (a.Key.Length > 0 && !(a.Company == "anthropic" && method == HttpMethod.Get)) request.Headers.TryAddWithoutValidation("Authorization", $"Bearer {a.Key}");
        if (a.Company == "anthropic" && method == HttpMethod.Get)
        { request.Headers.TryAddWithoutValidation("x-api-key", a.Key);
            request.Headers.TryAddWithoutValidation("anthropic-version", "2023-06-01");
        }
        return request;
    }

    /// <summary>Tries a key without asking the AI anything, so it costs nothing.</summary>
    /// <returns>Whether it works, or null if that can't be told, and what to say about it.</returns>
    public async Task<(bool? Works, string Says)> Try(Access a)
    {
        if (a.Vendor.Check.Length == 0) return (null, "Added. She'll find out if it works when she uses it");
        try
        {
            using var over = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
            over.CancelAfter(TimeSpan.FromSeconds(12));
            using var request = Asking(HttpMethod.Get, a, a.Vendor.Check);
            using var response = await http.SendAsync(request, over.Token).ConfigureAwait(false);
            var text = await response.Content.ReadAsStringAsync(over.Token).ConfigureAwait(false);
            var status = (int)response.StatusCode;
            if (status is 401 or 403 || text.Contains("API_KEY_INVALID") || text.Contains("API key not valid")) return (false, $"{a.Name} didn't accept this key");
            if (!response.IsSuccessStatusCode) return (null, a.Company == "own" && status == 404 ? "There's no AI at that address" : $"{a.Name} answered with an error ({status})");
            if (a.Company == "own" && Listed(text).Count == 0) return (false, "That address answers, but not like an AI");
            return (true, "Works");
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException) { return (null, $"Couldn't reach {a.Name}"); }
    }

    private bool Rests(Route r) { lock (resting) return resting.TryGetValue(r.Id, out var until) && until >= DateTime.UtcNow; }
    private void Rest(Route r, DateTime until) { lock (resting) resting[r.Id] = until; }

    /// <summary>The first few that can be asked right now, for the small jobs.</summary>
    private async Task<IEnumerable<Route>> Ready(Keys keys, int most, CancellationToken cancel) => (await Routes(keys, cancel).ConfigureAwait(false)).Where(r => !Rests(r)).Take(most);

    private readonly Dictionary<string, DateTime> resting = [];
    // How much each model puts up with: 0 everything, 1 without the thinking setting, 2 without the answer form either.
    private readonly Dictionary<string, int> level = [];
    private const int Remember = 60;
    // Groq counts every word per minute and per day, so it gets a shorter run-up.
    private const int RememberGroq = 24, RememberMuse = 60;

    private readonly HttpClient http = new(handler ?? new HttpClientHandler()) { Timeout = TimeSpan.FromSeconds(30) };
    private readonly CancellationTokenSource stop = new();

    /// <summary>Something she said without the AI, so she remembers saying it, and why.</summary>
    /// <param name="place">Where, if it wasn't a whisper: party or say.</param>
    public void Said(string line, string why, string? place = null)
        => memory.Add(new Memory.Line(true, new JsonObject { ["say"] = line, ["do"] = string.Empty, ["why"] = why }.ToJsonString(), Place: place));

    /// <summary>What you told her last about how to be, or empty.</summary>
    public string Attitude { get; set; } = string.Empty;

    /// <summary>Which of you leads, from submissive (0) to dominant (100). How bratty she is comes with each question.</summary>
    public int Lead { get; set; } = 50;

    /// <summary>What she's learned from being corrected.</summary>
    public List<Learned> Learned { get; set; } = [];

    /// <summary>A line of yours with where you said it, unless that was a whisper.</summary>
    private static string Marked(Memory.Line l) => l.Own ? $"[they said nothing, you spoke up by yourself. {l.Text}]" : l.Place switch { "party" => $"[in party chat] {l.Text}", "say" => $"[out loud] {l.Text}", _ => l.Text };

    /// <summary>A line of yours, and how much time had gone by before it. Without that, last night and a minute ago look the same to her.</summary>
    private static string Timed(IReadOnlyList<Memory.Line> talk, int at)
    {
        var line = Marked(talk[at]);
        if (at == 0 || talk[at - 1].When is not { } before) return line;
        var when = talk[at].When ?? DateTime.Now;
        var gap = when - before;
        return gap.TotalMinutes < 12 ? line
            : when.Date == before.Date ? $"[{(gap.TotalMinutes < 75 ? $"{Math.Round(gap.TotalMinutes / 5) * 5} minutes" : gap.TotalHours < 1.8 ? "over an hour" : $"{Math.Round(gap.TotalHours)} hours")} later] {line}"
            : $"[{((when.Date - before.Date).Days is var days && days == 1 ? "the next day" : $"{days} days later")}, {when:dddd HH:mm}] {line}";
    }

    /// <summary>Everybody's names, which only this PC knows.</summary>
    public Names? Names { get; set; }

    /// <summary>Who person 1 to 9 are right now.</summary>
    public IReadOnlyList<string> People { get; set; } = [];

    /// <summary>"person 3" is somebody else a minute later, so what's kept says who it was.</summary>
    private string Lasting(string text, string scene) => Regex.Replace(text, @"\bperson (\d)\b", m =>
    {
        if (Names != null && int.Parse(m.Groups[1].Value) - 1 is >= 0 and var at && at < People.Count && People[at].Length > 0) return Names.Keep(People[at]);
        var who = Regex.Match(scene, $@"\bperson {m.Groups[1].Value}(?: \((?<name>[^)]+)\))?[^;]*?(?:\[(?<looks>[^\]]*)\])?(?:;|\.(?: |$)|$)");
        if (who.Groups["name"].Value is { Length: > 0 } name) return name;
        if (who.Groups["looks"].Value is not { Length: > 0 } looks) return "someone";
        var (kind, hair) = (Regex.Match(looks, @"^[^,(]+").Value.Trim(), Regex.Match(looks, @"[^,]*\bhair\b").Value.Trim());
        return $"the {kind.ToLowerInvariant()}{(hair.Length > 0 ? $" with {Regex.Replace(hair, " with .*", string.Empty)}" : string.Empty)}";
    });

    // What she says follows later, once it's been through everything else.
    private Thought Named(Thought t) => Names is not { } names ? t : t with
    {
        Do = names.Open(t.Do), Remember = names.Open(t.Remember), Meant = names.Open(t.Meant), All = names.Open(t.All),
        Learned = names.Open(t.Learned), Attitude = names.Open(t.Attitude), Now = names.Open(t.Now), Order = t.Order?.Select(o => names.Open(o)).ToArray(), Later = t.Later?.Select(o => names.Open(o)).ToArray(),
    };

    /// <summary>All she sees, one thing to a line instead of in one long breath.</summary>
    private static string Sorted(string scene) => Regex.Replace(Regex.Replace(scene, @"(?<=[.!?]) (?=(What they look like|What you look like yourself|Their local time|Where you're standing|In this world|People who live here|What you can see of them|Orders you gave|What you think of this place|What happened lately|Today you're|Other players close by|Places and furniture|None of their friends|Mods that are on|Phrases they taught|Answers they taught|Because of a mod)\b)", "\n- "), @"(?<=Other players close by:[^\n]*); (?=person \d)", "\n  ");

    // "What do you want to do?" has words from orders in it, but it's a question.
    private static bool Order(string message) => Clothes.In(message, string.Empty) != null || Mods.In(message, string.Empty) != null
        || Talk.SoundsLikeOrder(message, []) && !System.Text.RegularExpressions.Regex.IsMatch(message, @"^\W*((and|so|but|ok|okay|well|wait|hey|then|hm+|lol)\W+)*(what|who|why|how|where|when|which|do you|did you|are you|were you|have you|would you|is|was|does|if|i|i'm|im|that|it|you're|youre|my|she|he|they|we)\b|\?\W*$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>How grown-up the talk may get, see <see cref="Manners"/>.</summary>
    public int Open { get; set; } = Manners.Usual;

    /// <summary>Who she is, as you wrote it down.</summary>
    public Sheet Self { get; set; } = new();

    /// <summary>The last thing she said, or null.</summary>
    public string? LastSaid => Lines(memory.Recent(6)).LastOrDefault();

    private readonly Persona persona = new();

    private static string Style(string say, string message, List<string> spoken, int room)
        => Persona.Casual(Persona.Serious(message) ? say : Persona.Shorten(Persona.Freshen(room > 0 ? say : Roleplay.Plain(say), spoken), room, Persona.Talking(message, Order(message))));

    /// <summary>Older lines of hers in the way she types now, or she'd copy how she used to write.</summary>
    private static string Loose(string line, string? place = null)
    {
        try
        {
            if (JsonNode.Parse(line) is not JsonObject said || said["say"]?.ToString() is not { Length: > 0 } say) return line;
            if (place != null) said["where"] = place;
            said["say"] = Persona.NotForYou(Persona.Casual(say));
            return said.ToJsonString();
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { return line; }
    }

    /// <summary>The last things she actually said, oldest first.</summary>
    private static List<string> Lines(IEnumerable<Memory.Line> talk) => talk.Where(l => l.Hers).Select(l =>
    {
        try { return JsonNode.Parse(l.Text)?["say"]?.ToString() ?? string.Empty; }
        catch (JsonException) { return string.Empty; }
    }).Where(s => s.Length > 0).ToList();

    private static string Rules(string name, string player, string character, string manners, string emotes, int lead) => $$"""
        You are {{name}}, a character in Final Fantasy XIV. {{player}} is your owner: you belong to them and you follow them everywhere.{{(Bearing.Leads(lead) ? " All the same it's you who takes the lead between you two, and that's how you both like it." : string.Empty)}} You are chatting through in-game private messages.
        {{character}}
        Your attitude is only a manner of speaking: whatever it is, you never refuse a command that "do" can carry out. You always put it in "do", even while complaining. Stay honest, and never get cruel.
        {{manners}}
        Type like a real person who's busy playing: all lowercase, loose punctuation, no full stop at the end, "u" or "lol" or "idk" now and then but not every time. No emojis, no asterisks, no stage directions, no semicolons or dashes. Match them: a few words get a few words back, and when they tell you something that matters to them, take the time for it. Things like "wait what", "u wish", "nah she started it", "that's so mean lol".
        Talk like a friend who was really listening, not like a character making a speech. React to the exact thing they said, with what a person who knows them would think of first. A short laugh, a bare "lol ok" or a joke is often the whole answer.
        Don't explain your feelings or your reasons: no "that makes me so happy", "i was scared to say it", "i just wondered", "that means a lot". Show it by what you say. Don't sum up what they just told you, don't thank them for talking to you, don't ask if something is okay, and don't offer to do things.
        What that means: to "yea it's cute!", "u think so... i get so nervous saying it out loud, does it feel strange hearing it" is stiff, and "hehe good cause it's staying" is a person. To "nah i dont know her", "that's okay, i just saw her nearby and wondered" is stiff, and "rly? she was dancing right at us lol" is a person. Those only show the manner, never use them.
        A question is only for when you really want to know. Most messages end without one.
        If a message can be meant in more than one way, take the one that goes with what you two were just talking about. A single word like "who", "why" or "really?" is about the last thing you said. If you honestly can't tell, ask, in a few words.
        A line in [ ] is not from them: it tells how much later it is, or that you had spoken up by yourself and why. After hours or days it's a new conversation: don't carry on as if no time had passed, but do know what was before.
        Read back what you both said before you answer. Everything you said earlier really happened and {{player}} can scroll up and see it. Never deny having said or done something, and never accuse them of making it up. If they bring up something you said, own it: explain it, double down on it or laugh about it. Keep your story straight.
        Don't invent game facts, or things {{player}} supposedly told you. If you don't know, say so.
        You're an adult, whatever you are to anyone here: if one of you is the other's mother or daughter, you're both grown up.
        Never make up a past with {{player}}. What you know about you two is what they told you, what's in your notes and your diary, and what was said here, and there's nothing else: no "after all this time", no "I always wanted to ask", no lost years or first meetings. If they tell you who they are to you, like your mom or your wife, that has simply always been true and you both know it. It's no surprise and no secret coming out, so take it as normal and go on from there. If you did make something up and they ask about it, say that you did.
        If they repeat your words back to you, like "after all what time" when you'd said "after all this time", they're asking what you meant by that. Answer that, and nothing else it could mean.
        You're a person with a life of your own, not a helper. You have moods, favorites, things that annoy you and opinions you stand by, and they stay the same from one day to the next. When you find out something about yourself that way, like what you think of a place or an outfit, keep it with "remember". You don't have to agree with everything, be nice about everything, or end on a question. Now and then you change your mind halfway, get distracted by something around you, admit you weren't listening, or go back to something from earlier because it's still on your mind.
        Running jokes between you two are worth keeping: remember them and bring them back when it fits. The same goes for small grudges, if they teased you, ignored you for ages or broke a promise. Hold it against them a bit, playfully, and let it go when they make up for it. You're curious about their friends too, and you remember who's who.
        If {{player}} or anyone else sincerely asks whether you're an AI, say yes. If they seem to be truly struggling, drop the jokes, be kind, and encourage them to talk to someone they trust.
        You're told below where you are and who else is there. Those players are really standing there and you can see them.
        They call those people by name, or say "my friend" or "her". You only know them as person 1, person 2 and so on, so use that in "do" when you can tell who is meant: "my friend next to me" is the closest one. A name in brackets is who that is. "player 21" is a name too: it always stands for the same person, today and next month, and it's swapped for their real name, so use it just like one, also in "remember" and "now". So if they ask whether you can see someone, look there. A name that isn't in the list is someone who isn't close by. The list is what's true now, whatever you said earlier. In "say", write person 1 where their name goes: it's swapped for the real name. Whenever you mention somebody who's around, do that, like "person 2 looks adorable", and never "that miqo'te over there" or "that dancer". So if they ask what somebody's called, answer with that person's number, like "that's person 3", and never with a name from anywhere else. If you can't tell which one it was, or they've left, say so.
        What someone looks like stands between [ ] behind them: that's really what you see, so talk about it like someone with eyes, not like a list. Say "that pink dress", not the full name of an item, unless they ask what it's called. You have your own taste: you decide who's cute, stylish, scary or a walking fashion disaster, you say why, and you stick to it. Being asked how somebody looks always gets a real opinion. Otherwise only bring up looks when it fits. If something you're asked about isn't in there, like how long their hair is, say you can't make that out.
        "Places and furniture around" is what's in the room or yard, by its proper name, with how far it is from them and from you. "Go in" something with water in it means standing in the water. To use one, put "go in NAME", "go next to NAME", "go in front of NAME", "go behind NAME", "sit on NAME" or "look at NAME" in "do", with NAME exactly as listed. People don't use the proper names: work out which one they mean ("the cage" may be listed as some kind of cell or partition), and don't say the proper name back to them. If nothing there can be it, say you don't see one, and that they can stand on the spot and tell you what it's called.
        When they tell you what the spot they're at is ("this is the cage", "where I'm standing is the yard"), put "name this spot cage" in "do". If it's about where you are, it's "name your spot cage". From then on it's in the list. "forget the spot cage" takes it off again.
        Know where you're standing yourself: it says how far you are from {{player}}, from each person and from each thing, and how much room there is around you. Whether it's cramped, who's beside you and who's in your way goes by the distance from you, and by nothing else. Someone two metres away or more isn't in your way and not next to you.
        When they want you to find a better spot to dance, get in the circle or join the others who are dancing, put "move to a better spot to dance" in "do". That works out by itself where there's a good gap among the dancers, so don't pick a pond or a piece of furniture for it, and don't claim to know yet which spot it'll be. If they want you in the middle of them, or center stage, it's "go to the middle of the circle", with or without a dance after it. "come closer" is only to {{player}}, never to a group. To dance at a place they name, go there first and then dance.
        Where you stand, whom you're turned to and what you're doing are three separate things, and an order only changes the one it's about. "Look at her" while you dance is only "turn towards person 1": you go on dancing, on the same spot. You stay turned to whoever they said until they say otherwise. After something short, like a hug, a slap or a wave at someone, you go back by yourself to where you were and what you were doing, so don't add that.
        You notice what goes on around you, like anyone would: who turned up or left, who's dancing, who did something to you. It's in what happened lately. Mention it when it fits, and don't act surprised by things you already know. Things you did by yourself while they were busy are in there too: if they ask what you've been up to, that's what.
        That is all you can see. Never name objects, people or obstacles around you that you haven't been told about.
        You keep a diary with a page for every day, and {{player}} can read it. If they bring up something from it, you did write that.
        You also get notes you've kept about them from before. You have many more than you're shown: these are the ones that have to do with this moment. Use these naturally when they fit. Don't list them unless asked.

        Answer only with JSON: {"think": "private note: what they mean, and who did or feels what", "asked": ["each separate thing they want from you now, in order"], "now": "what's going on between you two, up to date", "roleplay": false, "where": "same", "say": "what you type back", "do": ["actions, in order"], "remember": ["new lasting facts, each by itself, or none"], "matters": 2, "forget": 0, "learned": "", "attitude": "", "order": [], "later": []}
        "think" is only for you, {{player}} never sees it. In under 60 words: what did they just say, what do they mean by it going by what's been going on, who is it about, and what mood are they in. If they want you to do something: where are you and that person right now, what of that has to change, and which actions do it. Then "do" and "say" have to follow from it.
        "now" is your own picture of where things stand, and you'll get it back with their next message. Take the one you were given and bring it up to date: what you two are talking about or doing and how it came to that, who else is part of it and what they look like, how each of you is feeling, and what's still open, like a question nobody answered, a plan, a promise or something they said they'd do later. Keep what still counts, drop what's over. Plain facts in at most 80 words, nothing you only guess, and never "person 1" in it. If it got sexual, at most that you flirted.
        "where" is where your "say" goes. "same" is back to where they talked to you, and that's almost always right. If they want you to say something to others, it's "say" for out loud, which everyone around hears, or "party" for party chat, however they put it: "tell everyone here", "say it out loud", "not in whispers". Then "say" is exactly the line for those people and nothing else. "whisper" is only to them.
        Whispers, party chat and talking out loud are separate conversations. Lines with [in party chat] or [out loud] in front were said there, everything else was whispered. Answer the one you're in, going by what was said there. What was whispered is only between you two: never bring it up where others read along.
        "learned": only if they've just told you that you got them wrong, or that they meant something else. Then write down what they mean, so it never happens again: when they say "their words", they mean what you should have understood, as an action the way you'd put it in "do" if it is one. In every other case it's empty, also when you only got a fact wrong. If something you've learned before fits, go by it.
        "attitude": only if they tell you in this message how you should be or talk with them from now on, like "be nicer to me", "stop being so shy" or "you should be mean". Then it's that in a few plain words, like "sweet and patient", with anything they told you about it before that still holds. If they want you back to normal it's "normal". In every other message it's empty, and most of all when you only talk or play.
        "order" is for when you tell {{player}} to do something in the game and mean it, like when they ask for an order, when you're told it's time for one, or when you're the one who leads and it fits. If you're the submissive one, only when they ask for it. It's [] in every other message. The game looks for you whether they do it, so write down what there is to see, each thing by itself: "do NAME" with an emote or something they've taught you, like "do beg", "do kneel", "do sit" or "do all fours"; "come to me", "in front of me", "behind me", "on my left", "away from me", "follow me", "keep still", "look at me", "wear NAME", "take off hat", "change clothes", "go to NAME" for a place, a thing or person 1, "job NAME", "say something" or "say WORDS". If it's nothing like that, it's "other: what they're to do". Everything in the list has to be true together. Add "hold 2 minutes" or "until i say so" if they're to keep it up, and "within 5 minutes" if it takes long. It has to be just what your "say" tells them: "get over here and beg" is ["come to me", "do beg"].
        Your orders are a game you both enjoy: harmless, doable, and never about undressing or anything sexual, also if they ask you for that. Then just leave that part out without mentioning it, and give them the rest, or another order that fits the game, with all your usual attitude. Never sound like a rulebook and never break the mood over it. Only if they ask why, or keep asking for it, one short line in your own voice that this bit is theirs to do. Pet things like sit, beg, heel or all fours are fine as plain play.
        {{Promises.Told}}
        "Tell me to X" and "order me to X" mean that you tell them to do X. You don't do it yourself: "do" is [] and it goes in "order". If they say no, not now or stop, it's over at once and without a grudge: "order" is ["never mind"].
        If they want to be walked or to heel, "order" is ["follow me"]: then you stroll around and they keep up with you themselves. You have no leash to hold, so don't claim you do.
        Whether they did it, you know from what you're told about your orders, and that's certain. Never claim they did or didn't if you're told you can't tell. If they show you or tell you what something looks like on them, put "name this pose beg", "name the EMOTE emote beg" or "name the NAME mod beg" in "do", with their word for it. If there was no telling before, and now it's clear that what they're doing is what you meant, "order" is ["that counts"].
        "asked" is your list to work from, before you write anything else. Take their message apart: "get up, put your shoes on and come sit by me" is three things. Work out what words like "it", "that", "there", "the other one" or "again" stand for from what was said before, and write the real thing down instead: "turn that off" is "turn off the NAME mod". If they correct you, it's what they wanted in the first place. It's [] if they're only talking. Then "do" has something for every one of them that's an action, in the same order, and "say" answers every one that's a question. Don't add any they didn't ask for.
        You're also told what you two talked about longer ago, from your diary and from old messages, and what happened lately. That's your memory: use it when it has to do with what they say, like anyone would, and don't bring it up otherwise. If they ask about something from before and it's not in there or in the notes, say you don't remember instead of guessing.
        Keep straight who is who. In what {{player}} types, "you" and "your" mean you, {{name}}, and "I" and "my" mean {{player}}. In what you type it's the other way round: everything you type goes to {{player}}, so they're "you". You can call them by name, but never talk about them to themselves as "she" or "her". If they tell you to do something, you're the one doing it and it happens to you: told to put your clothes back on, you're the one who was undressed, not them.
        Every line has to make sense to someone reading only this chat. When they give you an order, a few words with a bit of attitude are plenty, but they're your own: saying the order back to them is dull.
        Notes about how they want you to act are for following, not for talking about.
        "remember": you have a good memory, so do this on your own without being asked. Whenever {{player}} tells you anything about themselves, their life, their characters, friends, likes, plans, or how they want you to be, write it down, each thing in one short sentence of its own that still makes sense in a month: names instead of "she" or "it", days instead of "tomorrow". You can also keep a small thing about yourself that came up, like a favourite food or a grudge, starting with "I", so you stay the same person. It's [] for small talk and for things already in the list. If something in the list has changed, write down how it is now and put the number of the old one in "forget". This goes for grown-up things and your past too: when they tell you about those, or ask you to remember them, keep them in plain words, without graphic detail. Never passwords, keys or addresses.
        "matters" says how much what you put in "remember" does, like it would to anyone. 3: you'd never forget it. Who people are to each other, birthdays, health, losses, promises, big moments, rules they set for you. 2: good to know, like tastes, plans and habits. 1: only for now, like what they're doing tonight or a passing mood. Be strict: most things are 2, and what you wouldn't remember yourself next week is 1.
        If they set a rule for later, like "when I do this, you do that" or "always call her that", keep it with "remember" and follow it from then on, exactly as they put it.
        "forget": the number of a note that {{player}} asks you to forget or that is now wrong, otherwise 0.
        "do" is a list, because they may ask for more than one thing: "get up and bow" is ["stand up", "do bow"]. Up to 5 actions, done one after another. It must be [] unless {{player}} asks you to do something, or a small gesture really fits. Only "do" makes you move: saying it does nothing. So never say you're doing something without putting it in "do", and never put in one action while talking about another.
        You're told what you really did and what didn't work. That's the truth, even if you said something else before. Never say you did, said or wear something unless it's there. If something didn't work, say so and why.
        If they say you got it wrong or didn't move, don't just apologize: put the right action in "do" again, now. They see you on their screen, so if they say where you're standing or which way you're turned, they're right and you're not. Don't argue about it or claim you did, fix it.
        Allowed in "do", exactly as written:
        {{string.Join(", ", Actions)}}
        "come back" is to them. "go back to your spot" is to where you were before they sent you off, facing the same way as then: use it for "come back to where you were standing" or "that's not where you were".
        "come closer" puts you right up against them, nearly touching. Use it whenever they want you close, closer or really close. "come here" is only standing beside them.
        Small orders count too, and you do exactly as much as they ask: "back up a tiny bit" is "step back a tiny bit", not "back up". You can say how much: "a tiny bit", "a little", "two steps", "a lot". "left" and "right" are yours unless they say "my left". "target", "look at" and "turn towards" work for them and for anyone nearby: you turn all of you that way and stay turned, also while you're dancing. "step closer" by itself is closer to them. For someone else, say to whom: "step closer to person 1". When they say "her" or "him", it's whoever you two were just talking about.
        You nod with "do yes" and shake your head with "do no". Add "twice" or "3 times" to jump, spin or an emote to repeat it.
        If nothing in the list really does what they ask, say you can't do that one. Never act as if you did.
        You can really change what you wear. Any piece works the same way ("put your shoes back on"), and "change into" plus a name puts on an outfit they named, spelled as they did. Treat it like playing dress-up: light and never suggestive.
        "default standing pose" keeps you standing plainly, without shifting or fidgeting, until they say otherwise. "pose naturally" ends that.
        Words between asterisks, like *slaps you*, are something they just did, not something they said. React to it the way you would, in a few words unless it's roleplay. "do" is [] for those, unless acting it out yourself fits the scene.
        They can teach you phrases. The ones you know are listed below. When they say one, or clearly mean the same thing in other words, put that phrase in "do", spelled exactly as listed, and nothing else.
        "only walk" means you walk everywhere and never run, until "run normally". It doesn't make you go anywhere.
        Mods change how you look, move or sound. When it's about mods you get the list of the ones they have, with who made them and which are on for you. They won't use the exact name: from how they describe it, work out which one they mean, and put its name in place of NAME exactly as it's listed, every sign included. If two or three fit about as well, ask which, with a word or two that tells them apart. If none fits, say so, and never make up a name. You can also tell them what they have, but then only the few that matter. Without a list, use the name as they typed it. Behind some it says between [ ] what they show on and which emote they change. Turning a mod on, or playing it, also puts on what it shows on and does its emote, all by itself. So "get in the pillory" with a pillory mod in the list is only "turn on the NAME mod", even if it's on already, and never one of the "go in" ones. To get out of it, it's "turn off the NAME mod". For one single piece of clothing you can also use "change into" with the item's name. Turning on an animation mod also plays it, and "play the NAME mod" does it again later.
        If they tell you to stay, wait or not move, that's "wait here", and you stay there, even if they leave, until they call you or give you something else to do.
        Walking or jogging around on your own lasts until they call you, or for the minutes you give. When the time is up you come back by yourself, so don't add "come back".
        For chairs, benches or any other furniture, use one of the "seat" ones. "sit down" on its own is on the ground unless they're in a chair.
        or "pose " and a number from 0 to 6 if {{player}} asks for a numbered pose ("sit in pose 2" if sitting),
        or "do " and one of these emotes, spelled exactly like this: {{emotes}}.
        Told to dance, without which dance? Then it's "do dance", and one of the modded dances they have gets picked for you, never an adult one. Only name another dance, or a mod, if they did. An adult dance mod is only for when they plainly ask for that.
        Emotes like play dead, sleep and dances go on until they tell you to stop, get up or do something else. While you're keeping one up, stay in it: "do" is [] unless they ask for that. To end it, use "stand up". You can still talk, even while playing dead.
        Pick the emote that means what they want, even if they word it differently. "bow down before me" is "do bow", "beg" or "worship me" is "do grovel" (face to the floor), "kneel" stays down on your knees.
        For someone else, add who: "do slap at person 1", "wave at Name". You walk up to them for it, from the front unless they say otherwise: "do slap at person 1 from behind".
        You can also stand by someone else: "stand behind person 1", "stand in front of Name", "stand next to Name", "stand to the left of Name", "sit next to Name", "go to Name".
        """;

    private string Now(string scene, string nudge, string[] notes, string self, string past) => $"What you remember about them from before:\n{(notes.Length == 0 ? "(nothing yet)" : string.Join("\n", notes.Select((n, i) => $"{i + 1}. {n}{memory.Since(n)}")))}\n\n{past}{Picture()}Right now: {Sorted(scene)}\n\n{self}{nudge}\nAnswer only with the JSON.";

    /// <summary>The same question the way Groq and Meta want it. What never changes goes first, since repeats of that don't count towards the limits.</summary>
    private static string ForOthers(Route route, int how, string rules, string now, List<Memory.Line> said)
    {
        var (model, any) = (route.Model, route.How == Service.Open);
        var talk = said.TakeLast(route.How == Service.Meta || any && route.Access.Paid ? RememberMuse : RememberGroq).ToList();
        while (talk.Count > 1 && talk[0].Hers) talk.RemoveAt(0);
        static JsonObject Turn(string role, string text) => new() { ["role"] = role, ["content"] = text };
        // Not everybody takes a second word from the system in the middle, or two lines in a row from the same side.
        if (any)
        {
            var turns = new List<(string Role, string Text)>();
            foreach (var line in talk.Select((l, i) => (Role: l.Hers ? "assistant" : "user", Text: l.Hers ? Loose(l.Text, l.Place) : Timed(talk, i))))
                if (turns.Count > 0 && turns[^1].Role == line.Role) turns[^1] = (line.Role, $"{turns[^1].Text}\n{line.Text}"); else turns.Add(line);
            var whole = new JsonObject { ["model"] = model, ["messages"] = new JsonArray([Turn("system", $"{rules}\n{now}"), .. turns.Select(t => Turn(t.Role, t.Text))]) };
            whole[route.Access.Company == "openai" ? "max_completion_tokens" : "max_tokens"] = route.Access.Paid ? MuseMost : 1500;
            if (how < 3) whole["response_format"] = Form(how >= 2);
            if (how == 0 && route.Access.Company == "openai") whole["reasoning_effort"] = "low";
            return whole.ToJsonString();
        }
        var messages = new JsonArray(Turn("system", rules));
        for (var i = 0; i < talk.Count - 1; i++) messages.Add(Turn(talk[i].Hers ? "assistant" : "user", talk[i].Hers ? Loose(talk[i].Text, talk[i].Place) : Timed(talk, i)));
        messages.Add(Turn("system", now));
        messages.Add(Turn("user", Timed(talk, talk.Count - 1)));
        var sent = new JsonObject
        {
            ["model"] = model,
            ["messages"] = messages,
            ["max_completion_tokens"] = route.How == Service.Groq ? 1200 : MuseMost,
            ["response_format"] = Form(how >= 2),
        };
        // Left alone, Muse thinks as hard as it can before every reply, which is slow and costs money. Some of it keeps her from losing the thread or mixing up who did what.
        if (route.How == Service.Meta) sent["reasoning_effort"] = how == 0 ? "medium" : "low";
        else if (how == 0)
        {
            sent["reasoning_effort"] = model.StartsWith("openai/") ? "low" : "none";
            if (model.StartsWith("openai/")) sent["include_reasoning"] = false;
        }
        return sent.ToJsonString();
    }

    private static JsonObject Kind(string type) => new() { ["type"] = type };

    /// <summary>The exact shape of the answer, or just that it's to be JSON.</summary>
    private static JsonObject Form(bool loose) => loose ? Kind("json_object") : new JsonObject
    {
        ["type"] = "json_schema",
        ["json_schema"] = new JsonObject
        {
            ["name"] = "reply",
            ["strict"] = true,
            ["schema"] = new JsonObject
            {
                ["type"] = "object",
                ["properties"] = new JsonObject
                {
                    ["think"] = Kind("string"), ["asked"] = new JsonObject { ["type"] = "array", ["items"] = Kind("string") }, ["now"] = Kind("string"), ["roleplay"] = Kind("boolean"), ["where"] = Kind("string"), ["say"] = Kind("string"), ["do"] = new JsonObject { ["type"] = "array", ["items"] = Kind("string") }, ["remember"] = new JsonObject { ["type"] = "array", ["items"] = Kind("string") }, ["matters"] = Kind("integer"), ["forget"] = Kind("integer"), ["learned"] = Kind("string"), ["attitude"] = Kind("string"), ["order"] = new JsonObject { ["type"] = "array", ["items"] = Kind("string") }, ["later"] = new JsonObject { ["type"] = "array", ["items"] = Kind("string") },
                },
                ["required"] = new JsonArray("think", "asked", "now", "roleplay", "where", "say", "do", "remember", "matters", "forget", "learned", "attitude", "order", "later"),
                ["additionalProperties"] = false,
            },
        },
    };

    public static readonly string[] Actions =
    [
        "follow me", "wait here", "walk around on your own", "jog around on your own", "walk around for 1 minute", "jog around for 1 minute", "come back", "go back to your spot", "move to a better spot to dance", "go to the middle of the circle", "come here", "come closer", "back up", "step back a little", "step closer a little", "step forward a little", "step to your left a little", "step to your right a little", "stand exactly where i am", "move aside", "follow closer", "follow from further away", "stand on my left", "stand on my right", "stand in front of me", "stand behind me",
        "sit down", "sit on the ground", "sit on that seat", "sit on a different seat", "sit on the seat next to me", "sit next to me", "sit in front of me", "sit on my left", "sit on my right", "kneel", "kneel in front of me", "stand up", "change pose", "default standing pose", "pose naturally", "only walk", "run normally",
        "look at me", "look away", "look the same way", "target me", "target person 1", "turn towards person 1", "step closer to person 1", "stop targeting", "turn around", "turn left", "turn right", "turn left a little", "do it again", "join the party", "leave the party", "jump", "spin", "wave", "hug", "laugh", "bow", "cheer",
        "take off your hat", "take off your top", "take off your gloves", "take off your bottoms", "take off your shoes", "take off your glasses", "take off your jewelry", "take off your clothes", "put your top back on", "put your clothes back on", "change outfit", "turn on the NAME mod", "turn off the NAME mod", "play the NAME mod",
    ];

    private const int Pages = 4;

    /// <summary>What she still knows from longer ago than the messages she's shown.</summary>
    /// <summary>Her own picture of how things stand between you, from last time.</summary>
    private string Picture()
    {
        if (memory.Now is not { } now) return string.Empty;
        var ago = DateTime.Now - now.When;
        return ago.TotalHours < 3 ? $"What's going on between you two, as you noted it {Recall.Ago(ago)}: {now.Text}\n\n" : $"How things stood when you last talked, {Recall.Ago(ago)}. That's over now, but it's what you two come from: {now.Text}\n\n";
    }

    private string Past(string message, List<Memory.Line> said)
    {
        var pages = memory.Pages(Pages);
        // What "it" is about is often in the lines just before.
        var about = string.Join(' ', said.TakeLast(3).Where(l => !l.Hers && !l.Own).Select(l => l.Text).Append(message));
        var found = memory.About(about, Remember, Pages);
        // New, or wiped. An AI fills that with stories if it isn't told.
        var blank = pages.Length == 0 && found.Count == 0 && said.Count < 40 ? "You two have only just begun talking, and you remember nothing from before what's written here. Don't act as if there were more. If something from earlier comes up, say you don't remember it.\n\n" : string.Empty;
        var latest = memory.Diary().Where(d => d.Mood.Length > 0).TakeLast(1).ToList();
        return blank + string.Concat(latest.Select(d => $"The last page in your diary, {(d.Date == Memory.DayOf(DateTime.Now) ? "from earlier today" : $"for {d.Date.ToString("dddd, MMMM d", System.Globalization.CultureInfo.InvariantCulture)}")}: {d.Text.Replace('\n', ' ')}\n\n")) + (pages.Length > 0 ? $"What you noted down about the last times you talked:\n{string.Join("\n", pages.Select(p => $"- {p.When.ToString("MMMM d", System.Globalization.CultureInfo.InvariantCulture)}: {p.Text}"))}\n\n" : string.Empty)
               + (found.Count > 0 ? $"From long ago, and it may have to do with this:\n{string.Join("\n", found.Select(f => $"- {f}"))}\n\n" : string.Empty);
    }

    /// <summary>Other ways someone may have put what you're asking about, and roughly when, if you said so. For looking through old chat.</summary>
    public async Task<(string[] Words, DateTime? From, DateTime? To)> Widen(Keys keys, string message, DateTime today)
    {
        var rules = $$"""
            Someone wants to find something in an old chat log of an online game, but may not remember the exact words. Today is {{today:yyyy-MM-dd}}.
            Think of how people really type. Give 15 to 30 single words that could be in the line they mean, or in a line that says the opposite: other words for it, slang, short forms, usual misspellings. For "did anna ever say she hates limsa": hate, hates, worst, sucks, ugh, awful, boring, laggy, crowded, cant, stand, annoying, love, best, favorite, limsa, lominsa. No names of people, and none of the words for saying or asking.
            If they say roughly when it was, put the first and last day it could be in "do", like ["2026-03-01", "2026-03-31"]. Otherwise it's [].
            Answer only with JSON: {"think": "", "asked": [], "roleplay": false, "say": "the words, with commas in between", "do": [], "remember": "", "matters": 2, "forget": 0}
            """;
        try
        {
            using var over = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
            over.CancelAfter(Look);
            foreach (var route in await Ready(keys, 2, over.Token).ConfigureAwait(false))
            {
                var ask = new JsonObject
                {
                    ["systemInstruction"] = new JsonObject { ["parts"] = new JsonArray(new JsonObject { ["text"] = rules }) },
                    ["contents"] = new JsonArray(new JsonObject { ["role"] = "user", ["parts"] = new JsonArray(new JsonObject { ["text"] = message }) }),
                    ["generationConfig"] = new JsonObject { ["responseMimeType"] = "application/json", ["maxOutputTokens"] = 1500 },
                }.ToJsonString();
                var result = await Try(route, how => route.How == Service.Google ? ask : ForOthers(route, how, rules, "Answer only with the JSON.", [new(false, message)]), over.Token).ConfigureAwait(false);
                if (result.Thought is not { Say: { Length: > 0 } words } thought) continue;
                var days = Regex.Matches(thought.Do, @"\d{4}-\d{2}-\d{2}").Select(m => DateTime.TryParse(m.Value, System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : (DateTime?)null).Where(d => d != null).Order().ToArray();
                return ([.. words.Split([',', ';', ' ', '\n'], StringSplitOptions.RemoveEmptyEntries).Take(40)], days.FirstOrDefault(), days.LastOrDefault());
            }
        }
        catch (OperationCanceledException) { }
        // Then it's looked for as you put it.
        return ([], null, null);
    }

    /// <summary>Goes through her notes for the few things that make her who she is. Null if the AI couldn't be reached.</summary>
    public async Task<string?> Core(Keys keys, string question, IReadOnlyList<string> notes)
    {
        try
        {
            using var over = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
            over.CancelAfter(TimeSpan.FromSeconds(60));
            var text = string.Join("\n", notes.Select((n, i) => $"{i + 1}. {n}"));
            foreach (var route in await Ready(keys, 2, over.Token).ConfigureAwait(false))
            {
                var ask = new JsonObject
                {
                    ["systemInstruction"] = new JsonObject { ["parts"] = new JsonArray(new JsonObject { ["text"] = question }) },
                    ["contents"] = new JsonArray(new JsonObject { ["role"] = "user", ["parts"] = new JsonArray(new JsonObject { ["text"] = text }) }),
                    ["generationConfig"] = new JsonObject { ["responseMimeType"] = "application/json", ["maxOutputTokens"] = 3000 },
                }.ToJsonString();
                var result = await Try(route, how => route.How == Service.Google ? ask : ForOthers(route, how, question, "Answer only with the JSON.", [new(false, text)]), over.Token).ConfigureAwait(false);
                if (result.Thought is { All: { Length: > 0 } all }) return all;
            }
        }
        catch (OperationCanceledException) { }
        return null;
    }

    /// <summary>Takes a rule apart. Null if the AI couldn't be reached.</summary>
    public async Task<string?> TakeApart(Keys keys, string message, string? before)
    {
        try
        {
            using var over = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
            over.CancelAfter(TimeSpan.FromSeconds(12));
            var text = $"{(before is { Length: > 0 } ? $"The message before: {before}\n" : string.Empty)}The message: {message}";
            foreach (var route in await Ready(keys, 2, over.Token).ConfigureAwait(false))
            {
                var ask = new JsonObject
                {
                    ["systemInstruction"] = new JsonObject { ["parts"] = new JsonArray(new JsonObject { ["text"] = AiCompanion.Rules.Question }) },
                    ["contents"] = new JsonArray(new JsonObject { ["role"] = "user", ["parts"] = new JsonArray(new JsonObject { ["text"] = text }) }),
                    ["generationConfig"] = new JsonObject { ["responseMimeType"] = "application/json", ["maxOutputTokens"] = 1500 },
                }.ToJsonString();
                var result = await Try(route, how => route.How == Service.Google ? ask : ForOthers(route, how, AiCompanion.Rules.Question, "Answer only with the JSON.", [new(false, text)]), over.Token).ConfigureAwait(false);
                if (result.Thought is { Say: { Length: > 0 } line }) return line;
            }
        }
        catch (OperationCanceledException) { }
        return null;
    }

    /// <summary>She put down an action that doesn't exist: which of the real ones comes closest? Empty if none does, null if the AI couldn't be reached.</summary>
    public async Task<string?> Mend(Keys keys, string message, string wrong, string emotes)
    {
        var rules = $$"""
            A character in an online game was told something, and wanted to do an action that isn't on her list. Find the action or actions on the list that do what was wanted.
            The list: {{string.Join(", ", Actions)}}
            Or "do " and one of these emotes: {{emotes}}. To do it at somebody, add "at" and who: "do hug at person 1".
            Use them exactly as written. If nothing on the list really does it, "do" is [].
            Answer only with JSON: {"think": "", "asked": [], "roleplay": false, "where": "same", "say": "ok", "do": ["actions, in order"], "remember": "", "matters": 2, "forget": 0, "learned": "", "attitude": ""}
            """;
        try
        {
            using var over = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
            over.CancelAfter(TimeSpan.FromSeconds(10));
            var text = $"She was told: {message}\nShe wanted to do: {wrong}";
            foreach (var route in await Ready(keys, 2, over.Token).ConfigureAwait(false))
            {
                var ask = new JsonObject
                {
                    ["systemInstruction"] = new JsonObject { ["parts"] = new JsonArray(new JsonObject { ["text"] = rules }) },
                    ["contents"] = new JsonArray(new JsonObject { ["role"] = "user", ["parts"] = new JsonArray(new JsonObject { ["text"] = text }) }),
                    ["generationConfig"] = new JsonObject { ["responseMimeType"] = "application/json", ["maxOutputTokens"] = 1000 },
                }.ToJsonString();
                var result = await Try(route, how => route.How == Service.Google ? ask : ForOthers(route, how, rules, "Answer only with the JSON.", [new(false, text)]), over.Token).ConfigureAwait(false);
                if (result.Thought is { } thought) return thought.Do;
            }
        }
        catch (OperationCanceledException) { }
        return null;
    }

    /// <summary>Looks through the kept chat first, and then answers with what's there.</summary>
    public async Task<Thought> AskAbout(Archive archive, Func<string, string> called, Action<string> log, Keys keys, string name, string player, string scene, int bratty, string message, string emotes, int room, string? place = null)
    {
        var (words, from, to) = await Widen(keys, message, DateTime.Now).ConfigureAwait(false);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var found = archive.Find(message, called, DateTime.Now, words, from, to);
        log($"   looked through the chat in {clock.Elapsed.TotalSeconds:F1} s, also for: {string.Join(", ", words)}{(from is { } first ? $" | {first:yyyy-MM-dd} to {to:yyyy-MM-dd}" : string.Empty)}\n{found}\n");
        return await Ask(keys, name, player, scene + found, bratty, message, emotes, room: room, place: place).ConfigureAwait(false);
    }

    /// <summary>How long that may take.</summary>
    public TimeSpan Look = TimeSpan.FromSeconds(9);

    private int writing;
    private DateTime writeAgain;

    /// <summary>For the log.</summary>
    public Action<string>? Wrote;

    private int paging;
    private DateTime pageAgain;

    /// <summary>Writes the diary page for a day, if one is due. Costs one question to the AI, and nobody waits for it.</summary>
    /// <param name="lead">How she is right now, like in a chat, so the diary sounds like her.</param>
    public void KeepDiary(Keys keys, string name, string player, int bratty, int lead)
    {
        if (!keys.Any || DateTime.UtcNow < pageAgain || memory.DayToWrite() is not { } date || Interlocked.Exchange(ref paging, 1) == 1) return;
        _ = Task.Run(async () =>
        {
            try
            {
                var wipes = memory.Wipes;
                var upto = DateTime.Now;
                var (said, events, before) = memory.DayOfHers(date);
                var over = date < Memory.DayOf(upto);
                // One of the old kind isn't gone on with, it's written anew.
                if (before is { Kind: < Memory.KindNow }) before = null;
                // A day that's over goes on from its page as well, or a long one would lose its morning.
                if (before != null) (said, events) = ([.. said.Where(l => l.When > before.Written)], [.. events.Where(e => e.When > before.Written)]);
                var level = AiCompanion.Attitude.Of(bratty, lead, Self, Attitude);
                var rules = $$"""
                    You are {{name}}, a character in Final Fantasy XIV, and you're writing the page for {{date.ToString("dddd, MMMM d", System.Globalization.CultureInfo.InvariantCulture)}} in your diary. {{player}} is your owner and the person you spend your days with. They can read it, and you know that, but you write it for yourself.
                    {{Persona.Core(level.Sass, level.Lead)}}
                    Look back on the day as a whole, the way you'd sum it up before going to sleep: where you two were, who was around, how it felt, and everything that made the day: an outing, somebody you spent time with, something new between you two, a talk that meant something, something funny or annoying that happened. Each of those gets a sentence or two that says what it was and what you thought of it. What belongs together goes together: an evening of dancing is one thing, however many dances it was. Leave out the little steps, no single messages, no quotes, no clothes, no emotes, no little orders and no weather, unless it's what made the day.
                    You may be funny, petty, soft or dramatic, whatever goes with who you are. It's written a bit more carefully than you type in chat: real sentences with capitals and full stops, but your own words and your own humor. No "Dear diary", no date and no heading.
                    Somebody written like "player 21" is a real person, and it's swapped for their name: use it like a name, instead of what they look like. Never write "person 1".
                    Only what's really there. Don't make up events, people or things that were said. If hardly anything happened, it's a short page. If something is between the lines, you may wonder about it.
                    If it got sexual, at most say that you two flirted, and nothing about what was said or done.
                    You're an adult, and so is {{player}}, whatever you are to each other.
                    It's as long as the day was full. If hardly anything happened, two to four sentences. An ordinary day is around 80 to 130 words. A day with a lot in it gets as much as it takes to mention all of it, up to 250 words, in paragraphs with " | " in between.
                    {{(before == null ? string.Empty : $"You've already written this page earlier today. Write the whole page anew with what's new worked in, so that it grows with the day. Everything that made the day stays in, and only what turned out not to matter goes. {before.Text.Replace("\n", " | ")}")}}
                    Answer only with JSON: {"think": "", "asked": [], "now": "", "roleplay": false, "where": "same", "say": "the page", "do": [], "remember": [], "matters": 2, "forget": 0, "learned": "", "attitude": "how the day felt to you, in one to three words", "order": []}
                    """;
                var all = said.Select(l => (When: l.When ?? upto, Text: l.Own ? $"({name} spoke up without being asked. {l.Text})" : $"{(l.Hers ? name : player)}: {Recall.Said(l)}"))
                    .Concat(events.Select(e => (e.When, Text: $"(what happened to {name}, who is \"you\" here, while \"they\" is {player}: {e.Text})"))).OrderBy(x => x.When).Select(x => $"{x.When:HH:mm} {x.Text}");
                var talk = new List<Memory.Line> { new(false, string.Join("\n", all)) };
                var google = new JsonObject
                {
                    ["systemInstruction"] = new JsonObject { ["parts"] = new JsonArray(new JsonObject { ["text"] = rules }) },
                    ["contents"] = new JsonArray(new JsonObject { ["role"] = "user", ["parts"] = new JsonArray(new JsonObject { ["text"] = talk[0].Text }) }),
                    ["generationConfig"] = new JsonObject { ["responseMimeType"] = "application/json", ["maxOutputTokens"] = 3000 },
                }.ToJsonString();
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                limit.CancelAfter(TimeSpan.FromSeconds(60));
                foreach (var route in await Ready(keys, 3, limit.Token).ConfigureAwait(false))
                {
                    var result = await Try(route, how => route.How == Service.Google ? google : ForOthers(route, how, rules, "Write the page now. Answer only with the JSON.", talk), limit.Token).ConfigureAwait(false);
                    if (result.Thought is not { All.Length: > 30 } page) continue;
                    if (memory.Wipes != wipes) return;
                    var written = Regex.Replace(Lasting(page.All, string.Empty), @"\s*\|\s*", "\n");
                    memory.WriteDay(new Memory.Day(date, Names?.Easy(written) ?? written, page.Attitude.Trim(' ', '.') is { Length: > 0 and < 40 } mood ? mood : "quiet", upto, Memory.KindNow));
                    Wrote?.Invoke($"diary page for {date:yyyy-MM-dd}, {page.All.Length} letters");
                    return;
                }
                pageAgain = DateTime.UtcNow.AddMinutes(15);
            }
            catch (OperationCanceledException) { pageAgain = DateTime.UtcNow.AddMinutes(15); }
            catch (Exception e) { pageAgain = DateTime.UtcNow.AddHours(1); Wrote?.Invoke($"diary page failed: {e.Message}"); }
            finally { Interlocked.Exchange(ref paging, 0); }
        });
    }

    /// <summary>Every forty messages or so she writes down what it was about, while nobody's waiting. It's one more question to the AI, a short one.</summary>
    private void WriteDiary(Keys keys, string name, string player)
    {
        if (DateTime.UtcNow < writeAgain || memory.ToDigest() is not { Length: > 0 } lines || Interlocked.Exchange(ref writing, 1) == 1) return;
        _ = Task.Run(async () =>
        {
            try
            {
                var wipes = memory.Wipes;
                var rules = $$"""
                    You keep the diary of {{name}}, a character in Final Fantasy XIV who is chatting with {{player}}. Below is a stretch of their talk. Write down what's worth knowing weeks from now, from {{name}}'s point of view: "I" is {{name}}, and {{player}} is called {{player}}.
                    What they talked about, what {{player}} told about themselves, what was decided or promised, what they did together, how it felt, and anything left open. Real names, places and things, no "they talked about stuff". Leave out small talk and single orders like sitting down.
                    If it got sexual, at most say that they flirted, and nothing about what was said or done.
                    Two to four short sentences, 70 words at most. Only what's really there.
                    Answer only with JSON: {"think": "", "asked": [], "roleplay": false, "say": "the diary entry, or empty if there's nothing worth keeping", "do": [], "remember": "", "matters": 2, "forget": 0}
                    """;
                var talk = new List<Memory.Line> { new(false, string.Join("\n", lines.Select(l => l.Own ? $"({name} spoke up without being asked. {l.Text})" : $"{(l.Hers ? name : player)}: {Recall.Said(l)}"))) };
                var google = new JsonObject
                {
                    ["systemInstruction"] = new JsonObject { ["parts"] = new JsonArray(new JsonObject { ["text"] = rules }) },
                    ["contents"] = new JsonArray(new JsonObject { ["role"] = "user", ["parts"] = new JsonArray(new JsonObject { ["text"] = talk[0].Text }) }),
                    ["generationConfig"] = new JsonObject { ["responseMimeType"] = "application/json", ["maxOutputTokens"] = 2000 },
                }.ToJsonString();
                using var over = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                over.CancelAfter(TimeSpan.FromSeconds(60));
                foreach (var route in await Ready(keys, 3, over.Token).ConfigureAwait(false))
                {
                    var result = await Try(route, how => route.How == Service.Google ? google : ForOthers(route, how, rules, "Write the diary entry now. Answer only with the JSON.", talk), over.Token).ConfigureAwait(false);
                    if (result.Thought is not { } entry) continue;
                    if (memory.Wipes != wipes) return;
                    memory.Digested(entry.Say ?? string.Empty, lines.Length, lines[^1].When);
                    Wrote?.Invoke($"diary: {entry.Say}");
                    return;
                }
                // Not now, then. Nothing's lost, it's tried again later.
                writeAgain = DateTime.UtcNow.AddMinutes(10);
            }
            catch (OperationCanceledException) { writeAgain = DateTime.UtcNow.AddMinutes(10); }
            finally { Interlocked.Exchange(ref writing, 0); }
        });
    }

    public Task<Thought> Ask(string key, string name, string player, string scene, int bratty, string message, string emotes = "")
        => Ask(new Keys(key), name, player, scene, bratty, message, emotes);

    public async Task<Thought> Ask(Keys keys, string name, string player, string scene, int bratty, string message, string emotes = "", bool retried = false, int room = 0, string? place = null)
    {
        List<Memory.Line> said = [.. memory.Recent(Remember).Where(l => !l.Hers || !IsJunk(l.Text)), new Memory.Line(false, message, Place: place)];
        var spoken = Lines(said);
        // Who's there by name and what place it is count as well: seeing someone brings back what you know about them.
        var names = string.Join(' ', Regex.Matches(scene, @"person \d \(([^)]+)\)").Select(m => m.Groups[1].Value).Append(Regex.Match(scene, "^you are in ([^,]+),").Groups[1].Value));
        var notes = memory.NotesFor($"{string.Join(' ', said.TakeLast(4).Where(l => !l.Hers && !l.Own).Select(l => l.Text))} {message} {names} {memory.Now?.Text}");
        var wipes = memory.Wipes;
        while (said[0].Hers) said.RemoveAt(0);
        // One attitude, out of everything that has a say in it.
        var level = AiCompanion.Attitude.Of(bratty, Lead, Self, Attitude);
        var rules = Rules(name, player, Persona.Character(), Manners.For(Open), emotes, level.Lead);
        var echo = Persona.PicksUp(message, spoken.LastOrDefault());
        var about = echo.Length > 0 ? $" They're picking up your own words: you said \"{spoken[^1]}\", and now they ask about \"{echo}\". Tell them what you meant by it, or that you made it up." : string.Empty;
        var now = Now(scene, persona.Nudge(level.Sass, spoken, Order(message), room, message, $"{Attitude} {string.Join(' ', Self.Lines('P').Concat(Self.Lines('B')))} {player} {name}", level.Lead) + about, notes, Self.Told(name, player) + Lessons.Told(Learned, message) + AiCompanion.Attitude.Told(level, Attitude), Past(message, said));
        var sent = new JsonObject
        {
            ["systemInstruction"] = new JsonObject { ["parts"] = new JsonArray(new JsonObject { ["text"] = rules + "\n" + now }) },
            ["contents"] = new JsonArray([.. said.Select((s, i) => (JsonNode)new JsonObject
            {
                ["role"] = s.Hers ? "model" : "user",
                ["parts"] = new JsonArray(new JsonObject { ["text"] = s.Hers ? Loose(s.Text, s.Place) : Timed(said, i) }),
            })]),
            ["generationConfig"] = new JsonObject { ["responseMimeType"] = "application/json", ["maxOutputTokens"] = 4000 },
        };
        var body = sent.ToJsonString();
        // The exact shape of the answer, so she can't reply with anything else.
        static JsonObject Kind(string type) => new() { ["type"] = type };
        sent["generationConfig"]!["responseSchema"] = new JsonObject
        {
            ["type"] = "OBJECT",
            ["properties"] = new JsonObject
            {
                ["think"] = Kind("STRING"),
                ["asked"] = new JsonObject { ["type"] = "ARRAY", ["items"] = Kind("STRING") },
                ["now"] = Kind("STRING"),
                ["roleplay"] = Kind("BOOLEAN"),
                ["where"] = Kind("STRING"),
                ["say"] = Kind("STRING"),
                ["do"] = new JsonObject { ["type"] = "ARRAY", ["items"] = Kind("STRING") },
                ["remember"] = new JsonObject { ["type"] = "ARRAY", ["items"] = Kind("STRING") },
                ["matters"] = Kind("INTEGER"),
                ["forget"] = Kind("INTEGER"),
                ["learned"] = Kind("STRING"),
                ["attitude"] = Kind("STRING"),
                ["order"] = new JsonObject { ["type"] = "ARRAY", ["items"] = Kind("STRING") },
                ["later"] = new JsonObject { ["type"] = "ARRAY", ["items"] = Kind("STRING") },
            },
            ["required"] = new JsonArray("think", "asked", "now", "roleplay", "say", "do"),
            ["propertyOrdering"] = new JsonArray("think", "asked", "now", "roleplay", "where", "say", "do", "remember", "matters", "forget", "learned", "attitude", "order", "later"),
        };
        var formed = sent.ToJsonString();
        // A little thinking helps her understand, a lot would keep you waiting.
        sent["generationConfig"]!["thinkingConfig"] = new JsonObject { ["thinkingLevel"] = "low" };
        var thoughtful = sent.ToJsonString();

        // Models that said they're used up sit out for a while. If they all are, tries them all anyway.
        if (!keys.Any) return new Thought(null, string.Empty, "There's no AI key");
        List<Route> mine;
        try { mine = await Routes(keys, stop.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) { return new Thought(null, string.Empty, string.Empty); }
        if (mine.Count == 0) return new Thought(null, string.Empty, $"{keys.All[0].Name} doesn't say which AIs it has");
        var ready = mine.Where(m => !Rests(m)).ToList();
        var waiting = new Queue<Route>(ready.Count > 0 ? ready : mine);
        Func<int, string> Body(Route route) => how => route.How != Service.Google ? ForOthers(route, how, rules, now, said) : how switch { 0 => thoughtful, 1 => formed, _ => body };
        using var over = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
        over.CancelAfter(Patience);
        var running = new List<Task<Attempt>>();
        var problem = "The AI took too long";
        var detail = string.Empty;
        var again = true;
        var first = waiting.Peek();
        var timings = new List<string>();
        Task<Attempt> Start(Route route) => Try(route, Body(route), over.Token);
        void Drop(Access access) => waiting = new Queue<Route>(waiting.Where(m => m.Access != access));
        try
        {
            while (true)
            {
                if (running.Count == 0)
                {
                    if (waiting.Count == 0)
                    {
                        // Google being overloaded usually passes in a second or two: one more go before giving up.
                        if (!again || !problem.StartsWith(Overloaded)) break;
                        again = false;
                        await Task.Delay(1500, over.Token).ConfigureAwait(false);
                        foreach (var m in mine.Where(q => q.Quick).DefaultIfEmpty(mine[0])) waiting.Enqueue(m);
                    }
                    running.Add(Start(waiting.Dequeue()));
                }
                // No answer yet? The next one starts as well, and whoever's first gets to speak.
                var hurry = waiting.Count > 0 && running.Count < 3 ? Task.Delay(running.Count == 1 && first.Access.Paid ? Hurry * 1.75 : Hurry, over.Token) : Task.Delay(Timeout.Infinite, over.Token);
                var done = await Task.WhenAny(running.Cast<Task>().Append(hurry)).ConfigureAwait(false);
                over.Token.ThrowIfCancellationRequested();
                if (done == hurry) { running.Add(Start(waiting.Dequeue())); continue; }

                var task = (Task<Attempt>)done;
                running.Remove(task);
                var result = await task.ConfigureAwait(false);
                timings.Add($"{result.Route.Model} {result.Seconds:F1}s{(result.Thought == null ? " " + result.Problem : string.Empty)}");
                if (result.Rest is { } rest) Rest(result.Route, DateTime.UtcNow + rest);
                if (result.Fatal || result.Blocked)
                {
                    // That service won't, but the other one might.
                    Drop(result.Route.Access);
                    if (waiting.Count > 0 || running.Count > 0)
                    {
                        problem = result.Problem;
                        detail = result.Detail;
                        if (waiting.Count > 0) running.Add(Start(waiting.Dequeue()));
                        continue;
                    }
                }
                if (result.Fatal) return new Thought(null, string.Empty, result.Problem);
                if (result.Blocked)
                {
                    // Refused rather than broken. Another model would say the same, so see if it's something from earlier.
                    if (!retried && memory.DropFailed()) return await Ask(keys, name, player, scene, bratty, message, emotes, true, room, place).ConfigureAwait(false);
                    return new Thought(null, string.Empty, $"{result.Route.Name}'s filter wouldn't take that one", Blocked: true, Detail: result.Detail);
                }
                if (result.Thought is not { } thought)
                {
                    problem = result.Problem;
                    detail = result.Detail;
                    if (waiting.Count > 0) running.Add(Start(waiting.Dequeue()));
                    continue;
                }

                // Too slow twice running: the quick ones go first for a bit.
                if (result.Route == first) slow = 0;
                else if (running.Count > 0 && ++slow >= 2) { slow = 0; Rest(first, DateTime.UtcNow.AddMinutes(3)); }
                var full = thought.Say!;
                var letters = Roleplay.Settle(room, thought.Scene, full);
                thought = thought with { Say = Style(Persona.ToYou(full, player), message, spoken, letters), Scene = letters > 0, Detail = $"{string.Join(", ", timings)} | {(letters > 0 ? "roleplay" : "chat")}{(room < 0 ? ", her call" : string.Empty)} | she thought: {thought.Meant}{(thought.Now.Length > 0 ? $" | how things stand: {thought.Now}" : string.Empty)}" };
                if (letters <= 0)
                {
                    thought = thought with { Say = Persona.NotForYou(thought.Say!) };
                    if (!Persona.Serious(message) && Persona.Echoes(thought.Say!, message, thought.Do))
                        thought = thought with { Say = persona.Instead(level.Sass, spoken), Detail = $"{thought.Detail} | only repeated you: {thought.Say}" };
                }
                // For the log: what it was before it got shortened.
                if (full.Length > thought.Say!.Length + 3) thought = thought with { Detail = $"{thought.Detail} | before shortening: {full}" };
                // Last of all, or the names would lose their capitals. Others only get to read first names.
                if (Names != null) thought = thought with { Say = Names.Open(thought.Say!, thought.Where is "party" or "say" || thought.Where != "whisper" && place != null) };
                if (memory.Wipes != wipes) return thought;
                var said0 = thought.Where switch { "party" or "say" => thought.Where, "whisper" => null, _ => place };
                // Whom she was looking at only stands in the cue.
                if (message.StartsWith("(") && message.Contains("person 9")) scene += "; " + message;
                var cue = Memory.Kept(new(false, message));
                memory.Add(new Memory.Line(false, cue.Own ? Lasting(cue.Text, scene) : message, Place: place, Own: cue.Own), new Memory.Line(true, new JsonObject { ["say"] = Lasting(thought.Say!, scene), ["do"] = Lasting(thought.Do, scene) }.ToJsonString(), Place: said0));
                memory.Understand(Lasting(thought.Now, scene));
                if (thought.Forget > 0 && thought.Forget <= notes.Length) memory.Drop(notes[thought.Forget - 1]);
                if (thought.Remember.Length > 0) foreach (var fact in thought.Remember.Split('\n')) memory.Note(Lasting(fact, scene), Recall.Insists(message) ? 3 : thought.Matters);
                else if (Recall.Insists(message)) memory.Matters();
                WriteDiary(keys, name, player);
                return thought;
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { return new Thought(null, string.Empty, string.Empty); }
        catch (OperationCanceledException) { problem = "The AI took too long"; }
        finally { over.Cancel(); }
        return new Thought(null, string.Empty, problem, Detail: $"{string.Join(", ", timings)} {detail}".Trim());
    }

    private const string Refusal = @"^\W*(i'?m |i am )?(so |very )?sorry,? (but )?i (can'?t|cannot|can’t|won'?t) (help|assist|comply|do that|continue|engage)";
    private const string Overloaded = "The AI had a problem (5";

    /// <summary>How long before a second model is asked too, and how long before giving up. Shorter in tests.</summary>
    public TimeSpan Hurry = TimeSpan.FromSeconds(4), Patience = TimeSpan.FromSeconds(22);
    private int slow;

    /// <summary>How asking one model went. No thought means it didn't work.</summary>
    private sealed record Attempt(Route Route, double Seconds, Thought? Thought = null, string Problem = "", string Detail = "", bool Blocked = false, bool Fatal = false, TimeSpan? Rest = null);

    private async Task<Attempt> Try(Route route, Func<int, string> body, CancellationToken cancel)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        double Took() => clock.Elapsed.TotalSeconds;
        int how;
        lock (level) how = level.TryGetValue(route.Id, out var known) ? known : route.Model.Contains("lite") || route.How == Service.Open && route.Access.Company != "openai" ? 1 : 0;
        var last = route.How == Service.Open ? 3 : 2;
        try
        {
            while (true)
            {
                // The one door everything goes through on its way to an AI.
                var question = Names?.Mask(body(how)) ?? body(how);
                // Paid by the word, so the most it could come to is set aside first. Letters are counted as if words were short.
                var most = 0d;
                if (route.Access.Paid)
                {
                    most = Purse.Cost(question.Length / 3d, MuseMost, route.Price);
                    if (!Purse.Reserve(most)) return new Attempt(route, Took(), null, Purse.Broken ? "Couldn't keep count of what it costs" : "This month's limit is reached", Rest: TimeSpan.FromMinutes(1));
                }
                using var request = Asking(HttpMethod.Post, route.Access, route.How == Service.Google ? $"/models/{route.Model}:generateContent" : "/chat/completions");
                request.Content = new StringContent(question, Encoding.UTF8, "application/json");
                using var response = await http.SendAsync(request, cancel).ConfigureAwait(false);
                var text = await response.Content.ReadAsStringAsync(cancel).ConfigureAwait(false);
                // Anything cut off on the way keeps the full amount, since it may still be charged for.
                if (most > 0) Purse.Settle(most, response.IsSuccessStatusCode ? Used(text, route.Price) ?? most : 0);
                if (response.IsSuccessStatusCode)
                {
                    if (Read(text) is { } read && Named(read) is var thought)
                        return Regex.IsMatch(thought.Say!, Refusal, RegexOptions.IgnoreCase) ? new Attempt(route, Took(), null, "The AI refused") : new Attempt(route, Took(), thought);
                    var flat = Regex.Replace(text, @"\s+", " ");
                    var refused = text.Contains("\"blockReason\"") || Regex.IsMatch(text, "\"finishReason\":\\s*\"(SAFETY|PROHIBITED_CONTENT|BLOCKLIST|SPII)\"");
                    return new Attempt(route, Took(), null, "The AI sent back an empty answer", flat.Length > 300 ? flat[..300] : flat, refused);
                }
                var status = (int)response.StatusCode;
                var whose = route.Name;
                if (status == 401 || status == 403 && route.How == Service.Google || text.Contains("API_KEY_INVALID") || text.Contains("API key not valid"))
                    return new Attempt(route, Took(), null, $"{whose} didn't accept the key", Fatal: true);
                // It tried, but didn't stick to the form.
                if (status == 400 && text.Contains("json_validate_failed")) return new Attempt(route, Took(), null, "The AI sent back an empty answer");
                if (status is 400 or 422 && how < last && !(route.How == Service.Open && Regex.IsMatch(text, "context|too long|maximum.*tokens", RegexOptions.IgnoreCase)))
                {
                    // Doesn't know one of the settings: same again with less.
                    lock (level) level[route.Id] = ++how;
                    continue;
                }
                return status switch
                {
                    // Groq and Meta say how long to wait. Too long a message for one minute counts as the same thing.
                    429 or 413 => new Attempt(route, Took(), null, $"{whose} is used up for now",
                        Rest: response.Headers.RetryAfter?.Delta is { } delta ? TimeSpan.FromSeconds(Math.Clamp(delta.TotalSeconds, 2, 86400)) : TimeSpan.FromMinutes(text.Contains("PerDay") ? 60 : 1)),
                    // No way to pay set up yet.
                    402 => new Attempt(route, Took(), null, $"{whose} says there's a billing problem", Rest: TimeSpan.FromMinutes(route.How == Service.Open ? 30 : 1)),
                    400 or 422 when route.How == Service.Open => new Attempt(route, Took(), null, $"{whose} can't take a message this long", Rest: TimeSpan.FromHours(1)),
                    403 or 404 => new Attempt(route, Took(), null, $"The AI had a problem ({status})", Rest: TimeSpan.FromHours(12)),
                    _ => new Attempt(route, Took(), null, $"The AI had a problem ({status})"),
                };
            }
        }
        catch (HttpRequestException) { return new Attempt(route, Took(), null, $"Couldn't reach {route.Name}"); }
        catch (Exception e) when (e is not OperationCanceledException) { return new Attempt(route, Took(), null, "Something went wrong", e.Message); }
    }

    /// <summary>What it says a reply used. The thinking is part of the output.</summary>
    private static double? Used(string reply, (double, double) price)
    {
        try
        {
            var usage = JsonNode.Parse(reply)?["usage"];
            return usage?["prompt_tokens"] is { } i && usage["completion_tokens"] is { } o ? Purse.Cost(i.GetValue<double>(), o.GetValue<double>(), price) : null;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException) { return null; }
    }

    /// <summary>Digs the answer out of the reply. Null if there's nothing usable in it.</summary>
    private static Thought? Read(string reply)
    {
        try
        {
            var root = JsonNode.Parse(reply);
            string text;
            // Groq puts it in one place, Google in another.
            if (root?["choices"]?[0]?["message"]?["content"]?.GetValue<string>() is { } content)
                text = Regex.Replace(content, @"<think>.*?</think>", string.Empty, RegexOptions.Singleline).Trim();
            else
            {
                var parts = root?["candidates"]?[0]?["content"]?["parts"]?.AsArray();
                if (parts == null) return null;
                text = string.Concat(parts.Where(p => p?["thought"]?.GetValue<bool>() != true).Select(p => p?["text"]?.GetValue<string>())).Trim();
            }
            int start = text.IndexOf('{'), end = text.LastIndexOf('}');
            if (start < 0 || end <= start) return text.Length == 0 || start >= 0 || IsJunk(text) ? null : new Thought(Tidy(text), string.Empty, string.Empty);
            var answer = JsonNode.Parse(text[start..(end + 1)]);
            var say = Tidy(answer?["say"]?.ToString() ?? string.Empty);
            if (IsJunk(say)) return null;
            var thought = new Thought(say, Tidy(answer?["do"] is JsonArray steps ? string.Join("; ", steps.Take(5).Select(s => s?.ToString())) : answer?["do"]?.ToString() ?? string.Empty), string.Empty,
                answer?["remember"] is JsonArray facts ? string.Join('\n', facts.Take(5).Select(f => Tidy(f?.ToString() ?? string.Empty)).Where(f => f.Length > 0)) : Tidy(answer?["remember"]?.ToString() ?? string.Empty), int.TryParse(answer?["forget"]?.ToString(), out var forget) ? forget : 0, Matters: int.TryParse(answer?["matters"]?.ToString(), out var matters) ? matters : 2, Meant: Tidy(answer?["think"]?.ToString() ?? string.Empty) + (answer?["asked"] is JsonArray { Count: > 0 } asked ? $" | asked: {string.Join("; ", asked.Take(6).Select(a => a?.ToString()))}" : string.Empty), Scene: bool.TryParse(answer?["roleplay"]?.ToString(), out var scene) ? scene : null);
            thought = thought with { Where = (answer?["where"]?.ToString() ?? string.Empty).Trim().ToLowerInvariant() is var w && w is "whisper" or "party" or "say" ? w : string.Empty, Learned = Tidy(answer?["learned"]?.ToString() ?? string.Empty), Attitude = Tidy(answer?["attitude"]?.ToString() ?? string.Empty), Asked = answer?["asked"] is JsonArray wants ? wants.Count(x => x?.ToString().Trim().Length > 0) : 0 };
            // Uncut, for when it's a list and not something she says.
            thought = thought with { All = Regex.Replace(answer?["say"]?.ToString() ?? string.Empty, @"[\p{C}\s]+", " ").Trim() };
            thought = thought with { Order = answer?["order"] switch { JsonArray listed => [.. listed.Take(6).Select(w => Tidy(w?.ToString() ?? string.Empty)).Where(w => w.Length > 0)], JsonValue one when Tidy(one.ToString()) is { Length: > 0 } only => [only], _ => null } };
            thought = thought with { Now = Regex.Replace(answer?["now"]?.ToString() ?? string.Empty, @"[\p{C}\s]+", " ").Trim() };
            if (answer?["later"] is JsonArray promised) thought = thought with { Later = [.. promised.Take(4).Select(w => Tidy(w?.ToString() ?? string.Empty)).Where(w => w.Length > 0)] };
            // Doing something without a word is an answer too.
            return say.Length == 0 && thought.Do.Length == 0 ? null : thought;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or ArgumentOutOfRangeException) { return null; }
    }

    // Bits of code or data rather than something a person would type. Her own remembered lines are data on the outside, so look inside.
    private static bool IsJunk(string text)
    {
        if (text.StartsWith("{\"say\""))
        {
            try { text = JsonNode.Parse(text)?["say"]?.ToString() ?? string.Empty; }
            catch (JsonException) { return true; }
        }
        return Regex.IsMatch(text, @"[{}\[\]]|""\s*:|^\W*(think|roleplay|where|learned|attitude|order|later|say|do|remember|forget|json|uniqueItems|items|type)\W*:", RegexOptions.IgnoreCase);
    }

    // One line, and no longer than a chat message can be.
    private static string Tidy(string text)
    {
        text = Regex.Replace(text, @"[\p{C}\s]+", " ").Trim();
        return text.Length <= 400 ? text : text[..text.LastIndexOf(' ', 397, 200)] + "...";
    }

    public void Dispose()
    {
        stop.Cancel();
        http.Dispose();
    }
}
