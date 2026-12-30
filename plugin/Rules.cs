using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace AiCompanion;

/// <summary>Something she does by herself when something happens: "the first time you see Anna in a while, hug her and say hi".</summary>
[Serializable]
public sealed class Rule
{
    public const string Arrive = "arrive", Leave = "leave", Emotes = "emote";

    /// <summary>A name, "friends", "party", "anyone", or "me" for you.</summary>
    public string Who = string.Empty;
    public string When = Arrive;
    /// <summary>The emote they have to do, or empty for any dance.</summary>
    public string Emote = string.Empty;
    /// <summary>How long they have to have been gone, for it to count as coming back.</summary>
    public double Hours = 0.25;
    /// <summary>What she does, in words, with {who} for them.</summary>
    public List<string> Does = [];
    /// <summary>What she says, roughly, and where: "say", "tell" or "party". Nothing means she keeps quiet.</summary>
    public string Says = string.Empty, Chat = "say";

    public string Told()
    {
        var who = Who switch { "me" => "you", "friends" => "your friends", "party" => "someone in your party", "anyone" => "someone", _ => Who };
        var when = When switch
        {
            Leave => $"when {who} {(Who == "me" ? "leave" : "leaves")}",
            Emotes => $"when {who} {(Who == "me" ? "do" : "does")} {(Emote.Length > 0 ? $"the {Emote} emote" : "a dance")}",
            _ => Hours >= 1 ? $"when I see {who} again after a while" : $"when I see {who}",
        };
        var what = Does.Select(d => d.Replace("{who}", Who == "me" ? "you" : "them")).ToList();
        if (Says.Length > 0) what.Add($"say {Says}{(Chat == "tell" ? " in a whisper to you" : Chat == "party" ? " in party" : " out loud")}");
        return $"{when}, I {Moments.Names(what)}";
    }
}

/// <summary>Understands rules, and knows when it's time for one. Has no game code in it.</summary>
public sealed class Rules
{
    private const RegexOptions Any = RegexOptions.IgnoreCase;
    private const string If = @"(?:when(?:ever)?|if|once|as soon as|(?:the |that )?(?:very )?(?:first|next|every|any|each) ?time|every ?time|any ?time)";
    private const string Happens = @"\b(?:see|sees|notice|spot|meet|meets|comes?|came|gets?|shows?|loads?|logs?|arrives?|appears?|joins?|is back|are back|returns?|leaves?|left|goes|waves?|dances?|hugs?|bows?|cheers?|claps?|pokes?|sits?|kneels?|does|do|starts?|laughs?|cries|blows?|online|offline|around|nearby|near)\b";

    /// <summary>Longer than this and it's "a while".</summary>
    public const double While = 2, Usual = 0.25;

    /// <summary>Could this be a rule? Only then is it worth a closer look.</summary>
    public static bool Maybe(string message)
    {
        var m = message.Trim();
        if (m.Length is < 12 or > 400) return false;
        // "When I say X" is a phrase to learn, and "when you see her, what do you think?" is a question.
        if (Regex.IsMatch(m, @"\b(?:when(?:ever)?|if|time) i (?:say|type|tell|ask|write|want)\b", Any)) return false;
        if (Regex.IsMatch(m, @"^\W*(?:what|who|why|how|where|did|do|does|are|is|was|were|have|has|when (?:did|do|does|is|are|was|were|will|can))\b", Any)) return false;
        if (m.EndsWith('?') && !Regex.IsMatch(m, @"\b(?:can|could|will|would) (?:you|u)\b", Any)) return false;
        return Regex.Match(m, $@"\b{If}\s+(?<c>.+)", Any | RegexOptions.Singleline) is { Success: true } found && Regex.IsMatch(found.Groups["c"].Value, Happens, Any)
               && Regex.IsMatch(m, @"\b(?:you|u|her|him|them|me|my|say|go|do|run)\b", Any);
    }

    /// <summary>"Forget the rule about Anna", "stop hugging Anna when you see her".</summary>
    public static List<Rule> Forget(string message, IReadOnlyList<Rule> rules)
    {
        if (!Regex.IsMatch(message, @"\b(?:forget|remove|delete|stop|cancel|don'?t|do not|no more)\b", Any)) return [];
        var plain = message.ToLowerInvariant();
        var about = Regex.IsMatch(plain, @"\brules?\b") || Regex.IsMatch(plain, $@"\b{If}\b", Any) || Regex.IsMatch(plain, @"\banymore\b");
        if (!about) return [];
        if (Regex.IsMatch(plain, @"\b(?:all|every|any)\b.*\brules\b")) return [.. rules];
        var named = rules.Where(r => r.Who == "me" ? Regex.IsMatch(plain, @"\bwhen i\b") : Regex.IsMatch(plain, $@"\b{Regex.Escape(r.Who.ToLowerInvariant())}\b")).ToList();
        // One of several about the same person: the one with the same thing in it.
        if (named.Count > 1 && named.Where(r => r.Does.Any(d => plain.Contains(d.Split(' ')[0]))).ToList() is { Count: > 0 } closer) return closer;
        return named;
    }

    public static bool AsksForList(string message) => Regex.IsMatch(message, @"\b(?:what|which|list|show me)\b.*\brules\b", Any);

    /// <summary>What the AI is asked, to take a rule apart.</summary>
    public const string Question = """
        You take apart one message to a companion character in an online game. In it, somebody may be telling her what to always do by herself when something happens later on. Example: "the first time you see anna in a while go hug her and say hi in say chat".
        If it's such a rule, "say" is exactly one line like this:
        who=anna | when=arrive | while=yes | emote= | do=hug THEM | says=hi | chat=say
        who: the name just as it's written, or friends, or party, or anyone if it's about somebody, people or everyone in general, or me if it's about something the writer does. If they wrote "her" or "them", take the name from the rest of the message or from the message before.
        when: arrive if they come, load in, log in, show up or are seen. leave if they go or log off. emote if they do an emote or dance.
        while: yes if it's only after not seeing them for some time, for the first time, or after they were offline. Otherwise no.
        emote: which emote they have to do, only for when=emote, or empty for any dance.
        do: what she should do, each a short command like "hug THEM", "wave at THEM", "dance", "sit next to THEM", with ; in between. THEM stands for that person, always in capitals. Leave out just walking up to them if she does something to them anyway. Empty if she should only talk.
        says: roughly what she should say, like "hi" or "that you missed them". Empty if she shouldn't talk.
        chat: say, party or tell. say if it isn't clear.
        If it's anything else, like a question, a story, or something to do right now, "say" is: none
        Answer only with JSON: {"think": "", "asked": [], "roleplay": false, "say": "the line, or none", "do": [], "remember": "", "matters": 2, "forget": 0}
        """;

    /// <summary>Reads the line the AI answered with.</summary>
    /// <param name="can">Says whether she can do that.</param>
    /// <param name="unclear">What she can't do, if that's why there's no rule.</param>
    public static Rule? Read(string line, string message, Func<string, bool> can, Func<string, string?> emote, out string unclear)
    {
        unclear = string.Empty;
        line = Regex.Replace(line, @"\bTHEM\b|<who>|\[who\]|\(who\)", "{who}");
        var parts = line.Split('|').Select(p => p.Split('=', 2)).Where(p => p.Length == 2).GroupBy(p => p[0].Trim().ToLowerInvariant()).ToDictionary(g => g.Key, g => g.First()[1].Trim().Trim('"'));
        string Get(string key) => parts.GetValueOrDefault(key, string.Empty);
        var who = Get("who");
        if (who.Length is < 2 or > 40) return null;
        // A name nobody wrote is made up.
        if (Regex.IsMatch(who, "^(?:any|some|every)(?:one|body)(?: else| new)?$|^(?:people|strangers?|all)$", Any)) who = "anyone";
        if (who.ToLowerInvariant() is var low && low is "anyone" or "me" or "friends" or "party") who = low;
        else if (Regex.IsMatch(low, @"^(?:her|him|them|they|she|he|\{who\}|you|it)$")) { unclear = "who you mean"; return null; }
        var rule = new Rule { Who = who, When = Get("when") is var w && w is Rule.Leave or Rule.Emotes ? w : Rule.Arrive, Hours = Get("while").StartsWith('y') ? While : Usual, Says = Get("says"), Chat = Get("chat") is var c && c is "tell" or "party" ? c : "say" };
        if (rule.Says is "no" or "none" or "nothing") rule.Says = string.Empty;
        if (rule.Says.Length > 160) rule.Says = rule.Says[..160];
        if (rule.When == Rule.Emotes && Get("emote") is { Length: > 0 } wanted && !Regex.IsMatch(wanted, "^(?:any|a )?(?: ?dance| ?dancing)$", Any))
        {
            if (emote(wanted) is not { } known) { unclear = $"what the {wanted} emote is"; return null; }
            rule.Emote = known;
        }
        foreach (var one in Get("do").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Take(5))
        {
            var does = Regex.Replace(one, $@"\b{Regex.Escape(who)}\b", "{who}", Any);
            if (!can(does)) { unclear = $"how to {does.Replace("{who}", "them")}"; return null; }
            rule.Does.Add(does);
        }
        return rule.Does.Count == 0 && rule.Says.Length == 0 ? null : rule;
    }

    /// <summary>The plain ones she gets without asking the AI: "when you see Anna, hug her and say hi". Null if it's worded any other way.</summary>
    public static string? Plain(string message)
    {
        var m = Regex.Replace(message.Trim(), @"\s+", " ").TrimEnd('.', '!', '?');
        m = Regex.Replace(m, @"[\s,.]+(?:(?:can|could|will|would) (?:you|u) (?:do|remember) (?:that|it|this)(?: for me)?|ok(?:ay)?|got it|please|pls|from now on|every time|always)(?: please| from now on)*$", string.Empty, Any);
        // "For the first time, or if you haven't seen them in a while" is one and the same.
        m = Regex.Replace(m, @"[\s,]*\bor (?:if |when )?(?:you )?(?:haven'?t|have not) (?:seen|met) (?:her|him|them|[\p{L}'-]+) (?:in|for) (?:a (?:long )?while|a long time|ages)", " in a while", Any);
        m = Regex.Replace(m, @"\b(first time)[\s,]+in a while", "$1 in a while", Any);
        m = Regex.Replace(m, @"^(?:(?:ok(?:ay)?|hey|oh|like|now|please|so|and|from now on|remember|can you|could you|will you|i want you to|always)[\s,:]+)+", string.Empty, Any);
        var see = Regex.Match(m, $@"^(?<if>{If}) you (?:first )?(?:see|notice|spot|meet) (?<who>[\p{{L}}'-]+(?-i: [\p{{Lu}}][\p{{L}}'-]+)?)(?<how>(?: again| around| nearby| online| now| load(?:s|ing)? in| log(?:s|ging)? in| com(?:e|es|ing) (?:online|back)| show(?:s|ing)? up| after a (?:long )?while| in a (?:long )?while| for the first time(?: in a (?:long )?while)?)*)[\s,]+(?:then |i want you to |you should |please |can you )?(?<what>.+)$", Any);
        var comes = see.Success ? see : Regex.Match(m, $@"^(?<if>{If}) (?<who>[\p{{L}}'-]+(?-i: [\p{{Lu}}][\p{{L}}'-]+)?) (?:shows up|loads in|logs in|logs on|arrives|comes online|gets here|gets on|comes back|is back)(?<how>(?: again| after a (?:long )?while| in a (?:long )?while| for the first time(?: in a (?:long )?while)?)*)[\s,]+(?:then |i want you to |you should |please |can you )?(?<what>.+)$", Any);
        if (!comes.Success) return null;
        var who = comes.Groups["who"].Value;
        if (Regex.IsMatch(who, "^(?:her|him|them|me|us|my|a|the|it|that|this|you|i|he|she|they)$", Any)) return null;
        var after = Regex.IsMatch(comes.Groups["if"].Value + comes.Groups["how"].Value, "first|while", Any);
        var does = new List<string>();
        var (says, chat) = (string.Empty, "say");
        foreach (var one in Regex.Split(comes.Groups["what"].Value, @"\s*(?:,|\band then\b|\band\b|\bthen\b)\s*", Any).Where(p => p.Length > 0))
        {
            if (Regex.Match(one, @"^say (?<x>hi|hello|hey|hii+|welcome back|that you missed (?:her|him|them))(?: to (?:her|him|them|\k<who>))?(?<where> (?:in say(?: chat)?|out loud|in party(?: chat)?|in tells?))?$".Replace(@"|\k<who>", $"|{Regex.Escape(who)}"), Any) is { Success: true } speech)
            {
                says = Regex.Replace(speech.Groups["x"].Value, "(?:her|him)$", "them", Any);
                chat = speech.Groups["where"].Value.Contains("party", StringComparison.OrdinalIgnoreCase) ? "party" : speech.Groups["where"].Value.Contains("tell", StringComparison.OrdinalIgnoreCase) ? "tell" : "say";
                continue;
            }
            if (Regex.IsMatch(one, $@"^(?:go|run|walk)(?: up| over)*(?: to (?:her|him|them|{Regex.Escape(who)}))?$", Any)) { does.Add("go to {who}"); continue; }
            if (Regex.Match(one, $@"^(?:go |run )?(?<v>[a-z ]{{2,20}}?)(?<at> at)? (?:her|him|them|{Regex.Escape(who)})$", Any) is { Success: true } act) { does.Add($"{act.Groups["v"].Value.ToLowerInvariant()}{act.Groups["at"].Value} {{who}}"); continue; }
            // Anything more is for the AI to work out.
            return null;
        }
        if (does.Count > 1) does.Remove("go to {who}");
        return does.Count == 0 && says.Length == 0 ? null : $"who={who} | when=arrive | while={(after ? "yes" : "no")} | emote= | do={string.Join(';', does)} | says={says} | chat={chat}";
    }

    /// <summary>Someone who's around.</summary>
    /// <param name="Key">Stays the same for them.</param>
    /// <param name="Emotes">What they're doing goes by these names.</param>
    public readonly record struct Person(string Key, string Name, bool Friend, bool Party, bool You = false, IReadOnlyCollection<string>? Emotes = null, bool Dancing = false, float Away = 0);

    public static bool Fits(Rule rule, Person p) => rule.Who switch
    {
        "me" => p.You,
        "friends" => !p.You && p.Friend,
        "party" => !p.You && p.Party,
        "anyone" => !p.You,
        // Somebody with the same first name isn't them. If you're no friends either, the whole name says it.
        _ => !p.You && (p.Name.Equals(rule.Who, StringComparison.OrdinalIgnoreCase) || (p.Friend || p.Party) && p.Name.Split(' ').Contains(rule.Who, StringComparer.OrdinalIgnoreCase)),
    };

    private readonly List<(Rule Rule, string Key, DateTime At)> waiting = [];
    private readonly HashSet<string> doing = [];
    private readonly Dictionary<string, DateTime> rested = [], missing = [];
    // How long someone has been around, and when a rule about just anyone was last used.
    private readonly Dictionary<string, DateTime> since = [];
    private DateTime anyone;
    /// <summary>In a busy place there's always someone new. For people she has nothing to do with it's only now and then, and only who stays close by.</summary>
    public static readonly TimeSpan Between = TimeSpan.FromMinutes(8), Stays = TimeSpan.FromSeconds(12);
    public const float Close = 8f;
    private static string Mark(Rule r, string key) => $"{r.Who.ToLowerInvariant()}/{r.When}/{r.Emote}/{(r.Hours >= 1 ? "while" : "")}/{key}";

    /// <summary>For how many seconds the oldest one has been due.</summary>
    public float Due(DateTime now) => waiting.Count == 0 ? 0 : (float)waiting.Max(w => (now - w.At).TotalSeconds);

    /// <summary>Somewhere else now: nobody left, it was you two who did.</summary>
    public void Moved() { missing.Clear(); doing.Clear(); since.Clear(); }

    /// <param name="seen">When everyone was last seen, for each rule. Kept up to date here.</param>
    /// <param name="free">She can do something now.</param>
    /// <returns>The rule it's time for, and who for.</returns>
    public (Rule Rule, string Key)? Update(IReadOnlyList<Rule> rules, IReadOnlyList<Person> near, IDictionary<string, DateTime> seen, bool free, DateTime now)
    {
        waiting.RemoveAll(w => !rules.Contains(w.Rule) || now - w.At > TimeSpan.FromMinutes(w.Rule.When == Rule.Arrive ? 20 : 0.4) || w.Rule.When == Rule.Arrive && near.All(p => p.Key != w.Key));
        foreach (var gone in since.Keys.Where(k => near.All(p => p.Key != k)).ToList()) since.Remove(gone);
        foreach (var p in near) since.TryAdd(p.Key, now);
        // Whoever hasn't been seen for that long is new again anyway.
        if (seen.Count > 300) foreach (var old in seen.Where(s => now - s.Value > TimeSpan.FromHours(While + 1)).Select(s => s.Key).ToList()) seen.Remove(old);
        foreach (var rule in rules)
        {
            foreach (var p in near)
            {
                if (!Fits(rule, p)) continue;
                // Someone with a rule of their own gets that one.
                if (rule.Who is "anyone" or "friends" or "party" && rules.Any(r => r != rule && r.When == rule.When && r.Emote == rule.Emote && r.Who is not ("anyone" or "friends" or "party" or "me") && Fits(r, p))) continue;
                var stranger = rule.Who == "anyone" && !p.Friend && !p.Party;
                if (stranger && rule.When != Rule.Leave && !(seen.TryGetValue(Mark(rule, p.Key), out var met) && now - met <= TimeSpan.FromHours(rule.Hours)) && (p.Away > Close || now - since[p.Key] < Stays || now - anyone < Between || waiting.Any(w => w.Rule.Who == "anyone"))) continue;
                if (stranger && rule.When == Rule.Leave) continue;
                var mark = Mark(rule, p.Key);
                switch (rule.When)
                {
                    case Rule.Arrive when !p.You:
                        if (waiting.Any(w => w.Rule == rule && w.Key == p.Key)) break;
                        if (seen.TryGetValue(mark, out var last) && now - last <= TimeSpan.FromHours(rule.Hours)) seen[mark] = now;
                        else waiting.Add((rule, p.Key, now));
                        break;
                    case Rule.Leave when !p.You: missing[mark] = now; break;
                    case Rule.Emotes:
                        var does = rule.Emote.Length == 0 ? p.Dancing : p.Emotes?.Contains(rule.Emote) == true;
                        if (!does) { doing.Remove(mark); break; }
                        // Once when it starts, and not at every one of ten waves in a row.
                        if (doing.Add(mark) && (!rested.TryGetValue(mark, out var before) || now - before > TimeSpan.FromSeconds(20))) { rested[mark] = now; waiting.Add((rule, p.Key, now)); }
                        break;
                }
            }
            if (rule.When != Rule.Leave) continue;
            foreach (var (mark, last) in missing.Where(x => now - x.Value > TimeSpan.FromSeconds(12)).ToList())
            {
                if (!rules.Any(r => r.When == Rule.Leave && mark.StartsWith(Mark(r, string.Empty)))) { missing.Remove(mark); continue; }
                if (!mark.StartsWith(Mark(rule, string.Empty))) continue;
                missing.Remove(mark);
                waiting.Add((rule, mark[Mark(rule, string.Empty).Length..], now));
            }
        }
        if (!free) return null;
        // Lets them finish loading in, and takes a moment to notice. An emote is answered sooner.
        var at = waiting.FindIndex(w => now - w.At >= TimeSpan.FromSeconds(w.Rule.When == Rule.Arrive ? 4 : 0.8));
        if (at < 0) return null;
        var found = waiting[at];
        waiting.RemoveAt(at);
        if (found.Rule.Who == "anyone" && near.Any(p => p.Key == found.Key && !p.Friend && !p.Party)) anyone = now;
        if (found.Rule.When == Rule.Arrive) seen[Mark(found.Rule, found.Key)] = now;
        return (found.Rule, found.Key);
    }
}
