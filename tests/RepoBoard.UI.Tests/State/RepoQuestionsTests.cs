using RepoBoard.UI.State;

namespace RepoBoard.UI.Tests.State;

public sealed class RepoQuestionsTests
{
    private static RepoQuestion Question(string title) => new(title, "text", "OK", null, () => Task.CompletedTask);

    [Fact]
    public void A_question_asked_shows_and_tells_the_dialog()
    {
        var questions = new RepoQuestions();
        var raised = 0;
        questions.Changed += () => raised++;

        questions.Show(questions.Asking(), Question("a"));

        Assert.Equal("a", questions.Open?.Title);
        Assert.Equal(1, raised);
    }

    /// <summary>
    /// Two clicks whose questions read first: only the one asked last shows – a late answer of the first one never replaces
    /// it (review 0.5.0, A8).
    /// </summary>
    [Fact]
    public void Only_the_question_asked_last_shows()
    {
        var questions = new RepoQuestions();
        var first = questions.Asking();
        var second = questions.Asking();

        questions.Show(second, Question("second"));
        questions.Show(first, Question("first"));

        Assert.Equal("second", questions.Open?.Title);
    }

    /// <summary>A click while a question is open asks nothing: its answer never replaces the question being read (A8).</summary>
    [Fact]
    public void No_question_replaces_an_open_one()
    {
        var questions = new RepoQuestions();
        questions.Show(questions.Asking(), Question("open"));

        var ticket = questions.Asking();
        questions.Show(ticket, Question("late"));

        Assert.True(ticket < 0);
        Assert.Equal("open", questions.Open?.Title);
    }

    [Fact]
    public void An_answer_closes_the_question_and_hands_it_over_once()
    {
        var questions = new RepoQuestions();
        questions.Show(questions.Asking(), Question("a"));

        Assert.Equal("a", questions.Answer()?.Title);
        Assert.Null(questions.Open);
        Assert.Null(questions.Answer());
    }

    /// <summary>A ticket taken while a question was open stays void after it closed: a click then asked nothing.</summary>
    [Fact]
    public void A_ticket_from_while_a_question_was_open_stays_void()
    {
        var questions = new RepoQuestions();
        questions.Show(questions.Asking(), Question("open"));
        var during = questions.Asking();
        questions.Close();

        questions.Show(during, Question("late"));

        Assert.Null(questions.Open);
    }

    /// <summary>
    /// "Abort" in the row, the detail view opened while its question still read: the question came after, over the page,
    /// in the inert board – visible, not usable (code review WP-29, K5, reproduced). Behind a page nothing asked shows.
    /// </summary>
    [Fact]
    public void A_view_gone_behind_a_page_shows_no_question()
    {
        var questions = new RepoQuestions();
        var reading = questions.Asking();

        questions.Cancel();
        questions.Show(reading, Question("late"));
        Assert.Null(questions.Open);

        questions.Show(questions.Asking(), Question("open"));
        questions.Cancel();
        Assert.Null(questions.Open);
    }
}
