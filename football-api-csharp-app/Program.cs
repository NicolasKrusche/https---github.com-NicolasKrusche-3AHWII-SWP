using System.Globalization;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Caching.Memory;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddMemoryCache();
builder.Services.AddHttpClient("OpenLigaDb", client =>
{
    client.BaseAddress = new Uri("https://api.openligadb.de/");
    client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
    client.DefaultRequestHeaders.UserAgent.ParseAdd("football-api-csharp-app/2.0");
});
builder.Services.AddHttpClient("SportsDb", client =>
{
    client.BaseAddress = new Uri("https://www.thesportsdb.com/api/v1/json/3/");
    client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
    client.DefaultRequestHeaders.UserAgent.ParseAdd("football-api-csharp-app/2.0");
});

var app = builder.Build();

var openLigaLeagues = new[]
{
    new OpenLigaLeague("bl1", "Bundesliga", "Deutschland", 34),
    new OpenLigaLeague("bl2", "2. Bundesliga", "Deutschland", 34),
    new OpenLigaLeague("bl3", "3. Liga", "Deutschland", 38),
    new OpenLigaLeague("dfb", "DFB-Pokal", "Deutschland", 6),
    new OpenLigaLeague("cl", "Champions League", "Europa", 13)
};

var sportsDbLeagues = new[]
{
    new SportsDbLeague("4328", "Premier League", "England"),
    new SportsDbLeague("4335", "La Liga", "Spanien"),
    new SportsDbLeague("4332", "Serie A", "Italien"),
    new SportsDbLeague("4334", "Ligue 1", "Frankreich"),
    new SportsDbLeague("4480", "Champions League", "Europa")
};

app.UseDefaultFiles();
app.UseStaticFiles();

app.MapGet("/api/health", () => Results.Ok(new { ok = true, service = "football-api-csharp-app" }));
app.MapGet("/api/sources", () => Results.Ok(new
{
    primary = "OpenLigaDB",
    primaryInfo = "Offene Sportergebnis-API ohne Authentifizierung fuer Spieltage, Ergebnisse, Tore und Tabellen.",
    secondary = "TheSportsDB",
    secondaryInfo = "Crowd-sourced Sports Data and Artwork fuer internationale Spiele und Medien.",
    skipped = "Football Standings API wurde getestet, die veroeffentlichten Hosts waren aber nicht erreichbar."
}));

app.MapGet("/api/openliga", async (
    string? league,
    int? season,
    int? matchday,
    IHttpClientFactory httpClientFactory,
    IMemoryCache cache) =>
{
    var selectedLeague = openLigaLeagues.FirstOrDefault(item => item.Id == league) ?? openLigaLeagues[0];
    var selectedSeason = season is >= 2000 and <= 2100 ? season.Value : 2025;
    var selectedMatchday = Math.Clamp(matchday ?? selectedLeague.DefaultMatchday, 1, selectedLeague.DefaultMatchday);
    var client = httpClientFactory.CreateClient("OpenLigaDb");

    var matchesTask = GetCached<List<OpenLigaMatch>>(
        cache,
        $"openliga:matches:{selectedLeague.Id}:{selectedSeason}:{selectedMatchday}",
        () => client.GetFromJsonAsync<List<OpenLigaMatch>>($"getmatchdata/{selectedLeague.Id}/{selectedSeason}/{selectedMatchday}"));

    var tableTask = GetCached<List<OpenLigaTableRow>>(
        cache,
        $"openliga:table:{selectedLeague.Id}:{selectedSeason}",
        () => client.GetFromJsonAsync<List<OpenLigaTableRow>>($"getbltable/{selectedLeague.Id}/{selectedSeason}"));

    var allMatchesTask = GetCached<List<OpenLigaMatch>>(
        cache,
        $"openliga:all:{selectedLeague.Id}:{selectedSeason}",
        () => client.GetFromJsonAsync<List<OpenLigaMatch>>($"getmatchdata/{selectedLeague.Id}/{selectedSeason}"));

    await Task.WhenAll(matchesTask, tableTask, allMatchesTask);

    var allMatches = allMatchesTask.Result.Select(NormalizeOpenLigaMatch).ToList();
    var matches = matchesTask.Result.Select(NormalizeOpenLigaMatch).OrderBy(item => item.StartsAt).ToList();
    var table = tableTask.Result.Select((row, index) => NormalizeTableRow(row, index + 1, allMatches)).ToList();

    return Results.Ok(new OpenLigaDashboard(
        Source: "OpenLigaDB",
        UpdatedAt: DateTimeOffset.UtcNow,
        Leagues: openLigaLeagues,
        SelectedLeague: selectedLeague,
        Season: selectedSeason,
        Matchday: selectedMatchday,
        Matches: matches,
        Table: table,
        Insights: BuildInsights(allMatches, table)));
});

app.MapGet("/api/international", async (
    string? view,
    IHttpClientFactory httpClientFactory,
    IMemoryCache cache) =>
{
    var selectedView = string.IsNullOrWhiteSpace(view) ? "upcoming" : view;
    var endpoint = selectedView == "recent" ? "eventspastleague" : "eventsnextleague";
    var client = httpClientFactory.CreateClient("SportsDb");
    var tasks = sportsDbLeagues.Select(league => GetCached<SportsDbResponse>(
        cache,
        $"sportsdb:{endpoint}:{league.Id}",
        () => client.GetFromJsonAsync<SportsDbResponse>($"{endpoint}.php?id={league.Id}")));

    var responses = await Task.WhenAll(tasks);
    var matches = responses
        .SelectMany((response, index) => (response.Events ?? []).Select(item => NormalizeSportsDbMatch(item, sportsDbLeagues[index], selectedView)))
        .OrderBy(item =>
        {
            var ticks = (item.StartsAt ?? DateTimeOffset.MinValue).UtcTicks;
            return selectedView == "recent" ? -ticks : ticks;
        })
        .ToList();

    return Results.Ok(new
    {
        source = "TheSportsDB",
        updatedAt = DateTimeOffset.UtcNow,
        view = selectedView,
        leagues = sportsDbLeagues,
        matches
    });
});

app.Run();

static async Task<T> GetCached<T>(IMemoryCache cache, string key, Func<Task<T?>> fetch)
{
    var value = await cache.GetOrCreateAsync(key, async entry =>
    {
        entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(5);
        return await fetch();
    });

    return value ?? Activator.CreateInstance<T>();
}

static DashboardMatch NormalizeOpenLigaMatch(OpenLigaMatch match)
{
    var final = match.MatchResults?
        .OrderByDescending(result => result.ResultOrderId)
        .FirstOrDefault(result => result.ResultName.Contains("End", StringComparison.OrdinalIgnoreCase));

    final ??= match.MatchResults?.OrderByDescending(result => result.ResultOrderId).FirstOrDefault();
    var startsAt = ParseDate(match.MatchDateTimeUtc) ?? ParseDate(match.MatchDateTime);
    var goals = (match.Goals ?? [])
        .OrderBy(goal => goal.MatchMinute ?? 0)
        .Select(goal => new GoalEvent(
            Minute: goal.MatchMinute,
            Score: $"{goal.ScoreTeam1}:{goal.ScoreTeam2}",
            Player: string.IsNullOrWhiteSpace(goal.GoalGetterName) ? "Torschuetze offen" : goal.GoalGetterName,
            Note: goal.IsPenalty ? "Elfmeter" : goal.IsOwnGoal ? "Eigentor" : goal.IsOvertime ? "Nachspielzeit" : "Tor"))
        .ToList();

    return new DashboardMatch(
        Id: match.MatchId.ToString(CultureInfo.InvariantCulture),
        Source: "OpenLigaDB",
        LeagueId: match.LeagueShortcut,
        LeagueName: match.LeagueName,
        Round: match.Group?.GroupName ?? "",
        StartsAt: startsAt,
        HomeTeam: match.Team1?.TeamName ?? "Heimteam",
        AwayTeam: match.Team2?.TeamName ?? "Auswaertsteam",
        HomeShortName: match.Team1?.ShortName ?? "",
        AwayShortName: match.Team2?.ShortName ?? "",
        HomeBadge: match.Team1?.TeamIconUrl ?? "",
        AwayBadge: match.Team2?.TeamIconUrl ?? "",
        Score: final is null ? null : $"{final.PointsTeam1}:{final.PointsTeam2}",
        IsFinished: match.MatchIsFinished,
        Venue: match.Location?.LocationStadium ?? "Stadion offen",
        Goals: goals,
        Poster: "",
        Video: "");
}

static DashboardMatch NormalizeSportsDbMatch(SportsDbEvent match, SportsDbLeague league, string view)
{
    var startsAt = ParseDate(match.StrTimestamp) ?? ParseLocalDate(match.DateEventLocal ?? match.DateEvent, match.StrTimeLocal ?? match.StrTime);
    var homeScore = ParseNullableInt(match.IntHomeScore);
    var awayScore = ParseNullableInt(match.IntAwayScore);

    return new DashboardMatch(
        Id: match.IdEvent ?? Guid.NewGuid().ToString("N"),
        Source: "TheSportsDB",
        LeagueId: league.Id,
        LeagueName: match.StrLeague ?? league.Name,
        Round: string.IsNullOrWhiteSpace(match.IntRound) ? match.StrSeason ?? "" : $"Runde {match.IntRound}",
        StartsAt: startsAt,
        HomeTeam: match.StrHomeTeam ?? "Heimteam",
        AwayTeam: match.StrAwayTeam ?? "Auswaertsteam",
        HomeShortName: match.StrHomeTeam ?? "",
        AwayShortName: match.StrAwayTeam ?? "",
        HomeBadge: match.StrHomeTeamBadge ?? "",
        AwayBadge: match.StrAwayTeamBadge ?? "",
        Score: homeScore is null || awayScore is null ? null : $"{homeScore}:{awayScore}",
        IsFinished: view == "recent" || (match.StrStatus ?? "").Contains("finished", StringComparison.OrdinalIgnoreCase),
        Venue: match.StrVenue ?? "Stadion offen",
        Goals: [],
        Poster: FirstFilled(match.StrThumb, match.StrPoster, match.StrSquare, match.StrBanner),
        Video: match.StrVideo ?? "");
}

static TableRow NormalizeTableRow(OpenLigaTableRow row, int position, IReadOnlyCollection<DashboardMatch> allMatches) =>
    new(
        Position: position,
        Team: row.TeamName,
        ShortName: row.ShortName,
        Badge: row.TeamIconUrl,
        Points: row.Points,
        Matches: row.Matches,
        Won: row.Won,
        Draw: row.Draw,
        Lost: row.Lost,
        GoalsFor: row.Goals,
        GoalsAgainst: row.OpponentGoals,
        GoalDiff: row.GoalDiff,
        PointsPerMatch: row.Matches == 0 ? 0 : Math.Round((double)row.Points / row.Matches, 2),
        Form: BuildForm(row.TeamName, row.ShortName, allMatches));

static DashboardInsights BuildInsights(List<DashboardMatch> matches, List<TableRow> table)
{
    var finished = matches.Where(match => match.IsFinished && match.Score is not null).ToList();
    var upcoming = matches.Where(match => !match.IsFinished).OrderBy(match => match.StartsAt).FirstOrDefault();
    var goalRich = finished
        .OrderByDescending(match => match.Goals.Count)
        .ThenByDescending(match => SumScore(match.Score))
        .FirstOrDefault();
    var totalGoals = finished.Sum(match => SumScore(match.Score));
    var topScoringTeam = table.OrderByDescending(row => row.GoalsFor).FirstOrDefault();

    return new DashboardInsights(
        Leader: table.FirstOrDefault()?.Team ?? "-",
        MostGoalsMatch: goalRich is null ? "-" : $"{goalRich.HomeTeam} - {goalRich.AwayTeam}",
        NextKickoff: upcoming is null ? "-" : $"{upcoming.HomeShortName} - {upcoming.AwayShortName}",
        FinishedMatches: finished.Count,
        OpenMatches: matches.Count(match => !match.IsFinished),
        TotalGoals: totalGoals,
        AverageGoals: finished.Count == 0 ? 0 : Math.Round((double)totalGoals / finished.Count, 2),
        TopScoringTeam: topScoringTeam is null ? "-" : $"{topScoringTeam.ShortName} ({topScoringTeam.GoalsFor})");
}

static DateTimeOffset? ParseLocalDate(string? date, string? time) =>
    ParseDate($"{date}T{(string.IsNullOrWhiteSpace(time) ? "00:00:00" : time)}");

static DateTimeOffset? ParseDate(string? value) =>
    DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed) ? parsed : null;

static int? ParseNullableInt(string? value) =>
    int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var result) ? result : null;

static int SumScore(string? score)
{
    if (string.IsNullOrWhiteSpace(score))
    {
        return 0;
    }

    return score.Split(':').Select(part => int.TryParse(part, out var value) ? value : 0).Sum();
}

static string BuildForm(string teamName, string shortName, IReadOnlyCollection<DashboardMatch> matches)
{
    var teamTerms = new[] { teamName, shortName }
        .Where(value => !string.IsNullOrWhiteSpace(value))
        .ToArray();

    if (teamTerms.Length == 0)
    {
        return "";
    }

    var results = matches
        .Where(match => match.IsFinished && match.Score is not null && IsTeamMatch(match, teamTerms))
        .OrderByDescending(match => match.StartsAt ?? DateTimeOffset.MinValue)
        .Take(5)
        .Select(match => GetTeamResult(match, teamTerms))
        .Where(result => result is not null)
        .Select(result => result!)
        .ToArray();

    return string.Join("", results);
}

static bool IsTeamMatch(DashboardMatch match, IReadOnlyCollection<string> teamTerms) =>
    teamTerms.Any(term =>
        string.Equals(match.HomeTeam, term, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(match.AwayTeam, term, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(match.HomeShortName, term, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(match.AwayShortName, term, StringComparison.OrdinalIgnoreCase));

static string? GetTeamResult(DashboardMatch match, IReadOnlyCollection<string> teamTerms)
{
    if (match.Score is null)
    {
        return null;
    }

    var parts = match.Score.Split(':');
    if (parts.Length != 2 ||
        !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var home) ||
        !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var away))
    {
        return null;
    }

    var isHome = teamTerms.Any(term =>
        string.Equals(match.HomeTeam, term, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(match.HomeShortName, term, StringComparison.OrdinalIgnoreCase));

    var teamGoals = isHome ? home : away;
    var opponentGoals = isHome ? away : home;

    return teamGoals == opponentGoals ? "U" : teamGoals > opponentGoals ? "S" : "N";
}

static string FirstFilled(params string?[] values) =>
    values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) ?? "";

record OpenLigaLeague(string Id, string Name, string Country, int DefaultMatchday);
record SportsDbLeague(string Id, string Name, string Country);

record OpenLigaDashboard(
    string Source,
    DateTimeOffset UpdatedAt,
    IReadOnlyCollection<OpenLigaLeague> Leagues,
    OpenLigaLeague SelectedLeague,
    int Season,
    int Matchday,
    IReadOnlyCollection<DashboardMatch> Matches,
    IReadOnlyCollection<TableRow> Table,
    DashboardInsights Insights);

record DashboardInsights(string Leader, string MostGoalsMatch, string NextKickoff, int FinishedMatches, int OpenMatches, int TotalGoals, double AverageGoals, string TopScoringTeam);
record GoalEvent(int? Minute, string Score, string Player, string Note);

record DashboardMatch(
    string Id,
    string Source,
    string LeagueId,
    string LeagueName,
    string Round,
    DateTimeOffset? StartsAt,
    string HomeTeam,
    string AwayTeam,
    string HomeShortName,
    string AwayShortName,
    string HomeBadge,
    string AwayBadge,
    string? Score,
    bool IsFinished,
    string Venue,
    IReadOnlyCollection<GoalEvent> Goals,
    string Poster,
    string Video);

record TableRow(
    int Position,
    string Team,
    string ShortName,
    string Badge,
    int Points,
    int Matches,
    int Won,
    int Draw,
    int Lost,
    int GoalsFor,
    int GoalsAgainst,
    int GoalDiff,
    double PointsPerMatch,
    string Form);

record OpenLigaMatch(
    [property: JsonPropertyName("matchID")] int MatchId,
    [property: JsonPropertyName("matchDateTime")] string? MatchDateTime,
    [property: JsonPropertyName("matchDateTimeUTC")] string? MatchDateTimeUtc,
    [property: JsonPropertyName("leagueName")] string LeagueName,
    [property: JsonPropertyName("leagueShortcut")] string LeagueShortcut,
    [property: JsonPropertyName("matchIsFinished")] bool MatchIsFinished,
    [property: JsonPropertyName("group")] OpenLigaGroup? Group,
    [property: JsonPropertyName("team1")] OpenLigaTeam? Team1,
    [property: JsonPropertyName("team2")] OpenLigaTeam? Team2,
    [property: JsonPropertyName("matchResults")] List<OpenLigaResult>? MatchResults,
    [property: JsonPropertyName("goals")] List<OpenLigaGoal>? Goals,
    [property: JsonPropertyName("location")] OpenLigaLocation? Location);

record OpenLigaGroup([property: JsonPropertyName("groupName")] string GroupName, [property: JsonPropertyName("groupOrderID")] int GroupOrderId);
record OpenLigaTeam([property: JsonPropertyName("teamName")] string TeamName, [property: JsonPropertyName("shortName")] string ShortName, [property: JsonPropertyName("teamIconUrl")] string TeamIconUrl);
record OpenLigaLocation([property: JsonPropertyName("locationStadium")] string? LocationStadium);
record OpenLigaResult([property: JsonPropertyName("resultName")] string ResultName, [property: JsonPropertyName("pointsTeam1")] int PointsTeam1, [property: JsonPropertyName("pointsTeam2")] int PointsTeam2, [property: JsonPropertyName("resultOrderID")] int ResultOrderId);
record OpenLigaGoal([property: JsonPropertyName("matchMinute")] int? MatchMinute, [property: JsonPropertyName("goalGetterName")] string? GoalGetterName, [property: JsonPropertyName("scoreTeam1")] int ScoreTeam1, [property: JsonPropertyName("scoreTeam2")] int ScoreTeam2, [property: JsonPropertyName("isPenalty")] bool IsPenalty, [property: JsonPropertyName("isOwnGoal")] bool IsOwnGoal, [property: JsonPropertyName("isOvertime")] bool IsOvertime);
record OpenLigaTableRow([property: JsonPropertyName("teamName")] string TeamName, [property: JsonPropertyName("shortName")] string ShortName, [property: JsonPropertyName("teamIconUrl")] string TeamIconUrl, [property: JsonPropertyName("points")] int Points, [property: JsonPropertyName("matches")] int Matches, [property: JsonPropertyName("won")] int Won, [property: JsonPropertyName("draw")] int Draw, [property: JsonPropertyName("lost")] int Lost, [property: JsonPropertyName("goals")] int Goals, [property: JsonPropertyName("opponentGoals")] int OpponentGoals, [property: JsonPropertyName("goalDiff")] int GoalDiff);

record SportsDbResponse([property: JsonPropertyName("events")] List<SportsDbEvent>? Events);
record SportsDbEvent(
    [property: JsonPropertyName("idEvent")] string? IdEvent,
    [property: JsonPropertyName("strLeague")] string? StrLeague,
    [property: JsonPropertyName("strSeason")] string? StrSeason,
    [property: JsonPropertyName("strEvent")] string? StrEvent,
    [property: JsonPropertyName("strHomeTeam")] string? StrHomeTeam,
    [property: JsonPropertyName("strAwayTeam")] string? StrAwayTeam,
    [property: JsonPropertyName("intHomeScore")] string? IntHomeScore,
    [property: JsonPropertyName("intAwayScore")] string? IntAwayScore,
    [property: JsonPropertyName("intRound")] string? IntRound,
    [property: JsonPropertyName("strTimestamp")] string? StrTimestamp,
    [property: JsonPropertyName("dateEvent")] string? DateEvent,
    [property: JsonPropertyName("dateEventLocal")] string? DateEventLocal,
    [property: JsonPropertyName("strTime")] string? StrTime,
    [property: JsonPropertyName("strTimeLocal")] string? StrTimeLocal,
    [property: JsonPropertyName("strVenue")] string? StrVenue,
    [property: JsonPropertyName("strStatus")] string? StrStatus,
    [property: JsonPropertyName("strHomeTeamBadge")] string? StrHomeTeamBadge,
    [property: JsonPropertyName("strAwayTeamBadge")] string? StrAwayTeamBadge,
    [property: JsonPropertyName("strThumb")] string? StrThumb,
    [property: JsonPropertyName("strPoster")] string? StrPoster,
    [property: JsonPropertyName("strSquare")] string? StrSquare,
    [property: JsonPropertyName("strBanner")] string? StrBanner,
    [property: JsonPropertyName("strVideo")] string? StrVideo);
