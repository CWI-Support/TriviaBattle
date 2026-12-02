using TriviaBattle.Core.Questions;

namespace TriviaBattle.Core.Matches;

/// <summary>One answer given during a match.</summary>
/// <param name="OwnerId">
/// Who the answer counts for: a station id in individual modes, or a team id in 2v2 Group.
/// </param>
/// <param name="Number">1-based: this owner's 1st, 2nd, 3rd... answer.</param>
/// <param name="PressedByStationId">The station whose button press gave the answer.</param>
/// <param name="Points">Points added (or, as a negative number, taken off) for this answer.</param>
/// <param name="ResponseTime">Time from the question appearing to the press.</param>
/// <param name="TimedOut">
/// Dungeon format: nobody answered before the monster's hourglass ran out. There was no press
/// (<see cref="AnswerIndex"/> is -1) and the question is gone.
/// </param>
public sealed record GivenAnswer(
    string OwnerId,
    int Number,
    Question Question,
    string PressedByStationId,
    int AnswerIndex,
    bool IsCorrect,
    int Points,
    DateTimeOffset PressedAt,
    TimeSpan ResponseTime,
    bool TimedOut = false);

/// <summary>
/// One answer owner's run through the questions during the Playing phase. Every player has
/// their own stream, except in 2v2 Group where each team shares one. Answering (right or wrong)
/// moves straight on to the next question, so the faster you go, the more you answer.
///
/// Each stream has its own question order (so neighbours can't read ahead on each other's
/// screens). If someone gets through every question, the order starts again from the top.
/// A Dungeon floor can ask for a difficulty: the next question is then the first in the order of
/// that difficulty not yet asked (or the first not yet asked, if none of that difficulty is left).
/// </summary>
public sealed class QuestionStream(string ownerId, IReadOnlyList<Question> questionOrder)
{
    private readonly List<GivenAnswer> _answers = new();
    // Its own copy: a rival's Shuffle Hex reorders the answers of the question up (ShuffleCurrent).
    private readonly List<Question> _order = questionOrder.ToList();
    private readonly bool[] _asked = new bool[questionOrder.Count];
    private int _current;

    public string OwnerId { get; } = ownerId;

    /// <summary>The question on screen now (also the one shown first, before Playing starts).</summary>
    public Question CurrentQuestion => _order[_current];

    /// <summary>1-based number of the current question for this owner.</summary>
    public int CurrentNumber => _answers.Count + 1;

    /// <summary>When the current question appeared (or will: after a battle beat it's a moment ahead). Null until Playing starts.</summary>
    public DateTimeOffset? CurrentShownAt { get; private set; }

    /// <summary>With the Lockout penalty: buttons are dead until this time. Null when not locked out.</summary>
    public DateTimeOffset? LockedOutUntil { get; private set; }

    public IReadOnlyList<GivenAnswer> Answers => _answers;

    public GivenAnswer? LastAnswer => _answers.Count > 0 ? _answers[^1] : null;

    public bool IsLockedOutAt(DateTimeOffset time) => LockedOutUntil != null && time < LockedOutUntil;

    /// <summary>Shows the current question from now: the first one when Playing starts, the same one again after a continue.</summary>
    public void Start(DateTimeOffset now) => CurrentShownAt = now;

    /// <summary>
    /// Records an answer to the current question and moves on to the next one, which appears at
    /// <paramref name="nextShownAt"/>: straight away, or after a Dungeon battle beat.
    /// </summary>
    /// <param name="wanted">The difficulty the next question should be (a Dungeon floor's mix); null = the next in order.</param>
    public void Record(GivenAnswer answer, DateTimeOffset nextShownAt, Difficulty? wanted = null)
    {
        _answers.Add(answer);
        _asked[_current] = true;
        _current = NextIndex(wanted);
        CurrentShownAt = nextShownAt;
    }

    /// <summary>Before any answer: makes the first question one of this difficulty (if there is one).</summary>
    public void Prefer(Difficulty wanted)
    {
        if (_answers.Count == 0)
            _current = NextIndex(wanted);
    }

    /// <summary>
    /// The first question in the order not asked yet (and not <paramref name="except"/>), of the wanted difficulty if one is
    /// left. All asked: start over.
    /// </summary>
    private int NextIndex(Difficulty? wanted, int except = -1)
    {
        if (_asked.All(asked => asked))
            Array.Clear(_asked);

        var fallback = -1;
        for (var i = 0; i < _order.Count; i++)
        {
            if (_asked[i] || i == except)
                continue;
            if (wanted == null || _order[i].Difficulty == wanted)
                return i;
            if (fallback < 0)
                fallback = i;
        }
        return fallback;
    }

    /// <summary>
    /// Questions for something outside the stream (a Dungeon special room asks its own), counted as asked so the stream
    /// won't ask them again: ones not asked yet, of the wanted difficulty first, then any other, then (a small set of
    /// questions) ones asked before. Never the one up now, unless it's the only question there is. Doesn't change
    /// what's up now.
    /// </summary>
    public IReadOnlyList<Question> TakeExtra(Difficulty wanted, int count)
    {
        var others = Enumerable.Range(0, _order.Count).Where(i => i != _current).ToList();
        var order = others.Where(i => !_asked[i] && _order[i].Difficulty == wanted)
            .Concat(others.Where(i => !_asked[i] && _order[i].Difficulty != wanted))
            .Concat(others.Where(i => _asked[i]))
            .DefaultIfEmpty(_current) // the only question there is
            .ToList();
        var taken = new List<Question>();
        for (var i = 0; i < count; i++)
        {
            var index = order[i % order.Count]; // fewer than asked for: they come round again
            _asked[index] = true;
            taken.Add(_order[index]);
        }
        return taken;
    }

    /// <summary>
    /// A rival's Shuffle Hex: the answers of the question up swap places, every one of them (its right answer moves with
    /// it). Returns where each answer went: <c>moved[old] = new</c>.
    /// </summary>
    public int[] ShuffleCurrent(Random random)
    {
        var question = CurrentQuestion;
        var count = question.Answers.Count;
        int[] from; // from[new] = old
        do
            from = Enumerable.Range(0, count).OrderBy(_ => random.Next()).ToArray();
        while (count > 1 && from.Where((old, at) => old == at).Any()); // until none is left where it was
        _order[_current] = question with { Answers = from.Select(old => question.Answers[old]).ToList(), CorrectIndex = Array.IndexOf(from, question.CorrectIndex) };
        var moved = new int[count];
        for (var at = 0; at < count; at++)
            moved[from[at]] = at;
        return moved;
    }

    /// <summary>
    /// A rival's Cursed Question, while the current question hasn't come up yet (a battle beat): it goes back unasked and one
    /// of the wanted difficulty comes up in its place (the first not asked yet; none left, any other not asked yet).
    /// </summary>
    public void SwapCurrentFor(Difficulty wanted)
    {
        var next = NextIndex(wanted, except: _current);
        if (next >= 0)
            _current = next;
    }

    public void LockOut(DateTimeOffset until) => LockedOutUntil = until;

    public void EndLockout() => LockedOutUntil = null;
}
