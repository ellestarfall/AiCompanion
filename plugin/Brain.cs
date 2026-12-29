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
public readonly record struct Thought(string? Say, string Do, string Problem, string Remember = "", int Forget = 0, bool Blocked = false, string Detail = "", string Meant = "", bool? Scene = null);

/// <summary>The AI services she can use.</summary>
public enum Service { Google, Groq, Meta }

/// <summary>Keys for them. Any one is enough. With more, the others cover when one is slow or used up.</summary>
public readonly record struct Keys(string Gemini, string Groq = "", string Muse = "")
{
    public bool Any => Gemini.Length + Groq.Length + Muse.Length > 0;
    public string For(string model) => Brain.Of(model) switch { Service.Groq => Groq, Service.Meta => Muse, _ => Gemini };

    /// <summary>Groq's keys all start the same way.</summary>
    public static bool LooksLikeGroq(string key) => key.StartsWith("gsk_");

    /// <summary>So do Google's.</summary>
    public static bool LooksLikeGoogle(string key) => key.StartsWith("AIza") || key.StartsWith("AQ.");
}

/// <summary>Her AI, through Meta, Groq and Google. Has no game code in it.</summary>
public sealed class Brain(Memory memory, HttpMessageHandler? handler = null, Purse? purse = null) : IDisposable
{
    // The paid one goes first, if there's a key for it. Then the smartest free one first, with a quick one to back it up. The free allowance is counted per model, so the next one takes over when one runs out.
    private static readonly string[] Models = [Muse, "openai/gpt-oss-120b", "gemini-4-hydrogen", "qwen/qwen3.8-27b", "gemini-3.5-flash-lite", "openai/gpt-oss-20b", "gemini-3.8-flash", "gemini-3.1-flash-lite"];

    private const string Muse = "muse-ember-1.1";
    // Thinking and talking together, which caps what one can cost. How much she types is limited separately.
    private const int MuseMost = 2500;

    public Purse Purse { get; } = purse ?? new Purse(string.Empty);

    internal static Service Of(string model) => model.StartsWith("muse") ? Service.Meta : model.Contains('/') ? Service.Groq : Service.Google;
    private static bool OnGroq(string model) => Of(model) == Service.Groq;
    private static string Host(string model) => Of(model) switch { Service.Groq => "Groq", Service.Meta => "Meta", _ => "Google" };
    private static bool Quick(string model) => model.Contains("lite") || OnGroq(model);
    private readonly Dictionary<string, DateTime> resting = [];
    // How much each model puts up with: 0 everything, 1 without the thinking setting, 2 without the answer form either.
    private readonly Dictionary<string, int> level = [];
    private const int Remember = 60;
    // Groq counts every word per minute and per day, so it gets a shorter run-up.
    private const int RememberGroq = 24, RememberMuse = 60;

    private readonly HttpClient http = new(handler ?? new HttpClientHandler()) { Timeout = TimeSpan.FromSeconds(30) };
    private readonly CancellationTokenSource stop = new();

    /// <summary>Something she said without the AI, so she remembers saying it, and why.</summary>
    public void Said(string line, string why)
        => memory.Add(new Memory.Line(true, new JsonObject { ["say"] = line, ["do"] = string.Empty, ["why"] = why }.ToJsonString()));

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
    private static string Loose(string line)
    {
        try
        {
            if (JsonNode.Parse(line) is not JsonObject said || said["say"]?.ToString() is not { Length: > 0 } say) return line;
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

    private static string Rules(string name, string player, string character, string manners, string emotes) => $$"""
        You are {{name}}, a character in Final Fantasy XIV. {{player}} is your owner: you belong to them, you know it, and you follow them everywhere. You are chatting through in-game private messages.
        {{character}}
        Your attitude is only a manner of speaking: whatever it is, you never refuse a command that "do" can carry out. You always put it in "do", even while complaining. Stay honest, and never get cruel.
        {{manners}}
        Type like a real person who's busy playing: all lowercase, loose punctuation, no full stop at the end, "u" or "lol" or "idk" now and then but not every time. No emojis, no asterisks, no stage directions, no semicolons or dashes. Quick remarks and orders get a few words. When you two are really talking, say enough to keep it going, two or three sentences if you have something to say, and be curious about them. Things like "wait what", "u wish", "nah she started it", "that's so mean lol".
        Read back what you both said before you answer. Everything you said earlier really happened and {{player}} can scroll up and see it. Never deny having said or done something, and never accuse them of making it up. If they bring up something you said, own it: explain it, double down on it or laugh about it. Keep your story straight.
        Don't invent game facts, or things {{player}} supposedly told you. If you don't know, say so.
        If {{player}} sincerely asks whether you're an AI, say yes. If they seem to be truly struggling, drop the jokes, be kind, and encourage them to talk to someone they trust.
        You're told below where you are and who else is there. Those players are really standing there and you can see them.
        They call those people by name, or say "my friend" or "her". You only know them as person 1, person 2 and so on, so use that in "do" when you can tell who is meant: "my friend next to me" is the closest one. A name in brackets is who that is, so if they ask whether you can see someone, look there. A name that isn't in the list is someone who isn't close by. The list is what's true now, whatever you said earlier. In "say" you can also write person 1, it's swapped for the real name.
        What someone looks like stands between [ ] behind them: that's really what you see, so talk about it like someone with eyes, not like a list. Say "that pink dress", not the full name of an item, unless they ask what it's called. You have your own taste: you decide who's cute, stylish, scary or a walking fashion disaster, you say why, and you stick to it. Being asked how somebody looks always gets a real opinion. Otherwise only bring up looks when it fits. If something you're asked about isn't in there, like how long their hair is, say you can't make that out.
        "Places and furniture around" is what's in the room or yard, by its proper name, with how far it is from them. To use one, put "go in NAME", "go next to NAME", "go in front of NAME", "go behind NAME", "sit on NAME" or "look at NAME" in "do", with NAME exactly as listed. People don't use the proper names: work out which one they mean ("the cage" may be listed as some kind of cell or partition), and don't say the proper name back to them. If nothing there can be it, say you don't see one, and that they can stand on the spot and tell you what it's called.
        When they tell you what the spot they're at is ("this is the cage", "where I'm standing is the yard"), put "name this spot cage" in "do". If it's about where you are, it's "name your spot cage". From then on it's in the list. "forget the spot cage" takes it off again.
        That is all you can see. Never name objects, people or obstacles around you that you haven't been told about.
        You also get notes you've kept about them from before. Use these naturally when they fit. Don't list them unless asked.

        Answer only with JSON: {"think": "private note: what they mean, and who did or feels what", "roleplay": false, "say": "what you type back", "do": ["actions, in order"], "remember": "one new lasting fact, or empty", "forget": 0}
        "think" is only for you, {{player}} never sees it. In under 25 words: what did they just say or ask, who is it about, and what would be a sensible thing to say back. Then "say" has to follow from it.
        Keep straight who is who. In what {{player}} types, "you" and "your" mean you, {{name}}, and "I" and "my" mean {{player}}. In what you type it's the other way round. If they tell you to do something, you're the one doing it and it happens to you: told to put your clothes back on, you're the one who was undressed, not them.
        Every line has to make sense to someone reading only this chat. When they give you an order, a few words with a bit of attitude are plenty, but they're your own: saying the order back to them is dull.
        Notes about how they want you to act are for following, not for talking about.
        "remember": you have a good memory, so do this on your own without being asked. Whenever {{player}} tells you anything about themselves, their life, their characters, friends, likes, plans, or how they want you to be, write it down in one short sentence. You can also keep a small thing about yourself that came up, like a favourite food or a grudge, starting with "I", so you stay the same person. Leave it empty for small talk and for things already in the list. This goes for grown-up things and your past too: when they tell you about those, or ask you to remember them, keep them in plain words, without graphic detail. Never passwords, keys or addresses.
        If they set a rule for later, like "when I do this, you do that" or "always call her that", keep it with "remember" and follow it from then on, exactly as they put it.
        "forget": the number of a note that {{player}} asks you to forget or that is now wrong, otherwise 0.
        "do" is a list, because they may ask for more than one thing: "get up and bow" is ["stand up", "do bow"]. Up to 5 actions, done one after another. It must be [] unless {{player}} asks you to do something, or a small gesture really fits. Only "do" makes you move: saying it does nothing. So never say you're doing something without putting it in "do", and never put in one action while talking about another.
        If they say you got it wrong or didn't move, don't just apologize: put the right action in "do" again, now.
        Allowed in "do", exactly as written:
        {{string.Join(", ", Actions)}}
        "come closer" puts you right up against them, nearly touching. Use it whenever they want you close, closer or really close. "come here" is only standing beside them.
        Small orders count too, and you do exactly as much as they ask: "back up a tiny bit" is "step back a tiny bit", not "back up". You can say how much: "a tiny bit", "a little", "two steps", "a lot". "left" and "right" are yours unless they say "my left". "target" and "look at" work for them and for anyone nearby.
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
        Emotes like play dead, sleep and dances go on until they tell you to stop, get up or do something else. While you're keeping one up, stay in it: "do" is [] unless they ask for that. To end it, use "stand up". You can still talk, even while playing dead.
        Pick the emote that means what they want, even if they word it differently. "bow down before me" is "do bow", "beg" or "worship me" is "do grovel" (face to the floor), "kneel" stays down on your knees.
        For someone else, add who: "do slap at person 1", "wave at Name". You walk up to them for it, from the front unless they say otherwise: "do slap at person 1 from behind".
        You can also stand by someone else: "stand behind person 1", "stand in front of Name", "stand next to Name", "stand to the left of Name", "sit next to Name", "go to Name".
        """;

    private static string Now(string scene, string nudge, string[] notes, string self) => $"What you remember about them from before:\n{(notes.Length == 0 ? "(nothing yet)" : string.Join("\n", notes.Select((n, i) => $"{i + 1}. {n}")))}\n\nRight now: {scene}\n\n{self}{nudge}\nAnswer only with the JSON.";

    /// <summary>The same question the way Groq and Meta want it. What never changes goes first, since repeats of that don't count towards the limits.</summary>
    private static string ForOthers(string model, int how, string rules, string now, List<Memory.Line> said)
    {
        var talk = said.TakeLast(OnGroq(model) ? RememberGroq : RememberMuse).ToList();
        while (talk.Count > 1 && talk[0].Hers) talk.RemoveAt(0);
        static JsonObject Turn(string role, string text) => new() { ["role"] = role, ["content"] = text };
        var messages = new JsonArray(Turn("system", rules));
        foreach (var line in talk.SkipLast(1)) messages.Add(Turn(line.Hers ? "assistant" : "user", line.Hers ? Loose(line.Text) : line.Text));
        messages.Add(Turn("system", now));
        messages.Add(Turn("user", talk[^1].Text));
        static JsonObject Kind(string type) => new() { ["type"] = type };
        var sent = new JsonObject
        {
            ["model"] = model,
            ["messages"] = messages,
            ["max_completion_tokens"] = OnGroq(model) ? 1200 : MuseMost,
            ["response_format"] = how >= 2 ? Kind("json_object") : new JsonObject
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
                            ["think"] = Kind("string"), ["roleplay"] = Kind("boolean"), ["say"] = Kind("string"), ["do"] = new JsonObject { ["type"] = "array", ["items"] = Kind("string") }, ["remember"] = Kind("string"), ["forget"] = Kind("integer"),
                        },
                        ["required"] = new JsonArray("think", "roleplay", "say", "do", "remember", "forget"),
                        ["additionalProperties"] = false,
                    },
                },
            },
        };
        // Left alone, Muse thinks as hard as it can before every reply, which is slow and costs money. Some of it keeps her from losing the thread or mixing up who did what.
        if (Of(model) == Service.Meta) sent["reasoning_effort"] = how == 0 ? "medium" : "low";
        else if (how == 0)
        {
            sent["reasoning_effort"] = model.StartsWith("openai/") ? "low" : "none";
            if (model.StartsWith("openai/")) sent["include_reasoning"] = false;
        }
        return sent.ToJsonString();
    }

    public static readonly string[] Actions =
    [
        "follow me", "wait here", "walk around on your own", "jog around on your own", "walk around for 1 minute", "jog around for 1 minute", "come back", "come here", "come closer", "back up", "step back a little", "step closer a little", "step forward a little", "step to your left a little", "step to your right a little", "stand exactly where i am", "move aside", "follow closer", "follow from further away", "stand on my left", "stand on my right", "stand in front of me", "stand behind me",
        "sit down", "sit on the ground", "sit on that seat", "sit on a different seat", "sit on the seat next to me", "sit next to me", "sit in front of me", "sit on my left", "sit on my right", "kneel", "kneel in front of me", "stand up", "change pose", "default standing pose", "pose naturally", "only walk", "run normally",
        "look at me", "look away", "look the same way", "target me", "target person 1", "stop targeting", "turn around", "turn left", "turn right", "turn left a little", "do it again", "join the party", "leave the party", "jump", "spin", "wave", "hug", "laugh", "bow", "cheer",
        "take off your hat", "take off your top", "take off your gloves", "take off your bottoms", "take off your shoes", "take off your glasses", "take off your jewelry", "take off your clothes", "put your top back on", "put your clothes back on", "change outfit", "turn on the NAME mod", "turn off the NAME mod", "play the NAME mod",
    ];

    public Task<Thought> Ask(string key, string name, string player, string scene, int bratty, string message, string emotes = "")
        => Ask(new Keys(key), name, player, scene, bratty, message, emotes);

    public async Task<Thought> Ask(Keys keys, string name, string player, string scene, int bratty, string message, string emotes = "", bool retried = false, int room = 0)
    {
        List<Memory.Line> said = [.. memory.Recent(Remember).Where(l => !l.Hers || !IsJunk(l.Text)), new Memory.Line(false, message)];
        var spoken = Lines(said);
        var notes = memory.Notes;
        var wipes = memory.Wipes;
        while (said[0].Hers) said.RemoveAt(0);
        var rules = Rules(name, player, Persona.Character(bratty), Manners.For(Open), emotes);
        var now = Now(scene, persona.Nudge(bratty, spoken, Order(message), room, message), notes, Self.Told());
        var sent = new JsonObject
        {
            ["systemInstruction"] = new JsonObject { ["parts"] = new JsonArray(new JsonObject { ["text"] = rules + "\n" + now }) },
            ["contents"] = new JsonArray([.. said.Select(s => (JsonNode)new JsonObject
            {
                ["role"] = s.Hers ? "model" : "user",
                ["parts"] = new JsonArray(new JsonObject { ["text"] = s.Hers ? Loose(s.Text) : s.Text }),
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
                ["roleplay"] = Kind("BOOLEAN"),
                ["say"] = Kind("STRING"),
                ["do"] = new JsonObject { ["type"] = "ARRAY", ["items"] = Kind("STRING") },
                ["remember"] = Kind("STRING"),
                ["forget"] = Kind("INTEGER"),
            },
            ["required"] = new JsonArray("think", "roleplay", "say", "do"),
            ["propertyOrdering"] = new JsonArray("think", "roleplay", "say", "do", "remember", "forget"),
        };
        var formed = sent.ToJsonString();
        // A little thinking helps her understand, a lot would keep you waiting.
        sent["generationConfig"]!["thinkingConfig"] = new JsonObject { ["thinkingLevel"] = "low" };
        var thoughtful = sent.ToJsonString();

        // Models that said they're used up sit out for a while. If they all are, tries them all anyway.
        var mine = Models.Where(m => keys.For(m).Length > 0).ToArray();
        if (mine.Length == 0) return new Thought(null, string.Empty, "There's no AI key");
        var ready = mine.Where(m => !resting.TryGetValue(m, out var until) || until < DateTime.UtcNow).ToArray();
        var waiting = new Queue<string>(ready.Length > 0 ? ready : mine);
        Func<int, string> Body(string model) => how => Of(model) != Service.Google ? ForOthers(model, how, rules, now, said) : how switch { 0 => thoughtful, 1 => formed, _ => body };
        using var over = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
        over.CancelAfter(Patience);
        var running = new List<Task<Attempt>>();
        var problem = "The AI took too long";
        var detail = string.Empty;
        var again = true;
        var first = waiting.Peek();
        var timings = new List<string>();
        Task<Attempt> Start(string model) => Try(model, keys.For(model), Body(model), over.Token);
        void Drop(Service service) => waiting = new Queue<string>(waiting.Where(m => Of(m) != service));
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
                        foreach (var m in mine.Where(Quick)) waiting.Enqueue(m);
                    }
                    running.Add(Start(waiting.Dequeue()));
                }
                // No answer yet? The next one starts as well, and whoever's first gets to speak.
                var hurry = waiting.Count > 0 && running.Count < 3 ? Task.Delay(running.Count == 1 && Of(first) == Service.Meta ? Hurry * 1.75 : Hurry, over.Token) : Task.Delay(Timeout.Infinite, over.Token);
                var done = await Task.WhenAny(running.Cast<Task>().Append(hurry)).ConfigureAwait(false);
                over.Token.ThrowIfCancellationRequested();
                if (done == hurry) { running.Add(Start(waiting.Dequeue())); continue; }

                var task = (Task<Attempt>)done;
                running.Remove(task);
                var result = await task.ConfigureAwait(false);
                timings.Add($"{result.Model} {result.Seconds:F1}s{(result.Thought == null ? " " + result.Problem : string.Empty)}");
                if (result.Rest is { } rest) resting[result.Model] = DateTime.UtcNow + rest;
                if (result.Fatal || result.Blocked)
                {
                    // That service won't, but the other one might.
                    Drop(Of(result.Model));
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
                    if (!retried && memory.DropFailed()) return await Ask(keys, name, player, scene, bratty, message, emotes, true, room).ConfigureAwait(false);
                    return new Thought(null, string.Empty, "Google's filter wouldn't take that one", Blocked: true, Detail: result.Detail);
                }
                if (result.Thought is not { } thought)
                {
                    problem = result.Problem;
                    detail = result.Detail;
                    if (waiting.Count > 0) running.Add(Start(waiting.Dequeue()));
                    continue;
                }

                // Too slow twice running: the quick ones go first for a bit.
                if (result.Model == first) slow = 0;
                else if (running.Count > 0 && ++slow >= 2) { slow = 0; resting[first] = DateTime.UtcNow.AddMinutes(3); }
                var full = thought.Say!;
                var letters = Roleplay.Settle(room, thought.Scene, full);
                thought = thought with { Say = Style(full, message, spoken, letters), Scene = letters > 0, Detail = $"{string.Join(", ", timings)} | {(letters > 0 ? "roleplay" : "chat")}{(room < 0 ? ", her call" : string.Empty)} | she thought: {thought.Meant}" };
                if (letters <= 0)
                {
                    thought = thought with { Say = Persona.NotForYou(thought.Say!) };
                    if (!Persona.Serious(message) && Persona.Echoes(thought.Say!, message, thought.Do))
                        thought = thought with { Say = persona.Instead(bratty, spoken), Detail = $"{thought.Detail} | only repeated you: {thought.Say}" };
                }
                // For the log: what it was before it got shortened.
                if (full.Length > thought.Say!.Length + 3) thought = thought with { Detail = $"{thought.Detail} | before shortening: {full}" };
                if (memory.Wipes != wipes) return thought;
                memory.Add(new Memory.Line(false, message), new Memory.Line(true, new JsonObject { ["say"] = thought.Say, ["do"] = thought.Do }.ToJsonString()));
                if (thought.Forget > 0 && thought.Forget <= notes.Length) memory.Drop(notes[thought.Forget - 1]);
                if (thought.Remember.Length > 0) memory.Note(thought.Remember);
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
    private sealed record Attempt(string Model, double Seconds, Thought? Thought = null, string Problem = "", string Detail = "", bool Blocked = false, bool Fatal = false, TimeSpan? Rest = null);

    private async Task<Attempt> Try(string model, string key, Func<int, string> body, CancellationToken cancel)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        double Took() => clock.Elapsed.TotalSeconds;
        int how;
        lock (level) how = level.TryGetValue(model, out var known) ? known : model.Contains("lite") ? 1 : 0;
        try
        {
            while (true)
            {
                var question = body(how);
                // Paid by the word, so the most it could come to is set aside first. Letters are counted as if words were short.
                var most = 0d;
                if (Of(model) == Service.Meta)
                {
                    most = Purse.Cost(question.Length / 3d, MuseMost);
                    if (!Purse.Reserve(most)) return new Attempt(model, Took(), null, Purse.Broken ? "Couldn't keep count of what Muse costs" : "This month's Muse limit is reached", Rest: TimeSpan.FromMinutes(1));
                }
                using var request = new HttpRequestMessage(HttpMethod.Post, Of(model) switch
                {
                    Service.Groq => "https://api.groq.com/openai/v1/chat/completions",
                    Service.Meta => "https://api.meta.ai/v1/chat/completions",
                    _ => $"https://generativelanguage.googleapis.com/v1beta/models/{model}:generateContent",
                });
                // In a header, so the key never ends up in an address or a log.
                if (Of(model) != Service.Google) request.Headers.TryAddWithoutValidation("Authorization", $"Bearer {key}");
                else request.Headers.TryAddWithoutValidation("x-goog-api-key", key);
                request.Content = new StringContent(question, Encoding.UTF8, "application/json");
                using var response = await http.SendAsync(request, cancel).ConfigureAwait(false);
                var text = await response.Content.ReadAsStringAsync(cancel).ConfigureAwait(false);
                // Anything cut off on the way keeps the full amount, since it may still be charged for.
                if (most > 0) Purse.Settle(most, response.IsSuccessStatusCode ? Used(text) ?? most : 0);
                if (response.IsSuccessStatusCode)
                {
                    if (Read(text) is { } thought)
                        return Regex.IsMatch(thought.Say!, Refusal, RegexOptions.IgnoreCase) ? new Attempt(model, Took(), null, "The AI refused") : new Attempt(model, Took(), thought);
                    var flat = Regex.Replace(text, @"\s+", " ");
                    var refused = text.Contains("\"blockReason\"") || Regex.IsMatch(text, "\"finishReason\":\\s*\"(SAFETY|PROHIBITED_CONTENT|BLOCKLIST|SPII)\"");
                    return new Attempt(model, Took(), null, "The AI sent back an empty answer", flat.Length > 300 ? flat[..300] : flat, refused);
                }
                var status = (int)response.StatusCode;
                var whose = Host(model);
                if (status == 401 || status == 403 && Of(model) == Service.Google || text.Contains("API_KEY_INVALID") || text.Contains("API key not valid"))
                    return new Attempt(model, Took(), null, $"{whose} didn't accept the key", Fatal: true);
                // It tried, but didn't stick to the form.
                if (status == 400 && text.Contains("json_validate_failed")) return new Attempt(model, Took(), null, "The AI sent back an empty answer");
                if (status == 400 && how < 2)
                {
                    // Doesn't know one of the settings: same again with less.
                    lock (level) level[model] = ++how;
                    continue;
                }
                return status switch
                {
                    // Groq and Meta say how long to wait. Too long a message for one minute counts as the same thing.
                    429 or 413 => new Attempt(model, Took(), null, "Free messages used up for now",
                        Rest: response.Headers.RetryAfter?.Delta is { } delta ? TimeSpan.FromSeconds(Math.Clamp(delta.TotalSeconds, 2, 86400)) : TimeSpan.FromMinutes(text.Contains("PerDay") ? 60 : 1)),
                    // No way to pay set up yet.
                    402 => new Attempt(model, Took(), null, $"{whose} says there's a billing problem", Rest: TimeSpan.FromMinutes(1)),
                    403 or 404 => new Attempt(model, Took(), null, $"The AI had a problem ({status})", Rest: TimeSpan.FromHours(12)),
                    _ => new Attempt(model, Took(), null, $"The AI had a problem ({status})"),
                };
            }
        }
        catch (HttpRequestException) { return new Attempt(model, Took(), null, $"Couldn't reach {Host(model)}"); }
        catch (Exception e) when (e is not OperationCanceledException) { return new Attempt(model, Took(), null, "Something went wrong", e.Message); }
    }

    /// <summary>What Meta says a reply used. The thinking is part of the output.</summary>
    private static double? Used(string reply)
    {
        try
        {
            var usage = JsonNode.Parse(reply)?["usage"];
            return usage?["prompt_tokens"] is { } i && usage["completion_tokens"] is { } o ? Purse.Cost(i.GetValue<double>(), o.GetValue<double>()) : null;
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
                Tidy(answer?["remember"]?.ToString() ?? string.Empty), int.TryParse(answer?["forget"]?.ToString(), out var forget) ? forget : 0, Meant: Tidy(answer?["think"]?.ToString() ?? string.Empty), Scene: bool.TryParse(answer?["roleplay"]?.ToString(), out var scene) ? scene : null);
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
        return Regex.IsMatch(text, @"[{}\[\]]|""\s*:|^\W*(think|roleplay|say|do|remember|forget|json|uniqueItems|items|type)\W*:", RegexOptions.IgnoreCase);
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
