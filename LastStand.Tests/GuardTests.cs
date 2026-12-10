using LastStand;
using Meitou.Simulation;

namespace LastStand.Tests;

/// <summary>The protection rule, tick by tick, as the system feeds it.</summary>
public class GuardTests
{
    static readonly Survivor A = new(new CharacterId(1, 1), "Ann");
    static readonly Survivor B = new(new CharacterId(2, 1), "Bo");
    static readonly Survivor C = new(new CharacterId(3, 1), "Cy");

    static GuardEvent Step(Guard g, long tick, bool attempted, params Survivor[] living) => g.Step(tick, living, attempted, allowed: true);

    [Fact]
    public void One_person_left_is_protected_and_asked_about_when_they_fall()
    {
        var g = new Guard();
        Assert.Equal(GuardEvent.None, Step(g, 1, false, A));
        Assert.Equal(A.Id, g.Protected);
        Assert.Equal(GuardEvent.Ask, Step(g, 2, true, A));
        Assert.Equal(A.Id, g.Asking);
        Assert.Equal(A.Id, g.Protected);
    }

    [Fact]
    public void Someone_is_protected_while_the_squad_lives_and_the_choice_is_stable()
    {
        var g = new Guard();
        Step(g, 1, false, A, B, C);
        Assert.Equal(A.Id, g.Protected);
        Step(g, 2, false, B, A, C);
        Assert.Equal(A.Id, g.Protected);   // no churn when the order changes
    }

    [Fact]
    public void A_protected_death_with_others_alive_is_let_through_and_protection_moves_on()
    {
        var g = new Guard();
        Step(g, 1, false, A, B);
        Assert.Equal(GuardEvent.Released, Step(g, 2, true, A, B));
        Assert.Equal(B.Id, g.Protected);
        Assert.Equal(CharacterId.None, g.Asking);
    }

    [Fact]
    public void The_last_two_dying_in_the_same_tick_leaves_the_protected_one_to_ask_about()
    {
        // Tick 2: both die at once. A (protected) is caught, B dies for real; tick 3 sees only A, who tried to die.
        var g = new Guard();
        Step(g, 1, false, A, B);
        Assert.Equal(GuardEvent.Ask, Step(g, 3, true, A));
        Assert.Equal(A.Id, g.Asking);
    }

    [Fact]
    public void Released_then_the_other_dies_too_the_other_is_asked_about()
    {
        var g = new Guard();
        Step(g, 1, false, A, B);
        Step(g, 2, true, A, B);            // A released, B protected
        // Tick 3: A's death goes through, and B dies in the same tick: B is caught.
        Assert.Equal(GuardEvent.Ask, Step(g, 4, true, B));
        Assert.Equal(B.Id, g.Asking);
    }

    [Fact]
    public void A_released_person_who_survived_is_protected_again_when_nobody_else_is_left()
    {
        var g = new Guard();
        Step(g, 1, false, A, B);
        Step(g, 2, true, A, B);            // A released (someone healed them in time), B protected
        Assert.Equal(GuardEvent.Released, Step(g, 3, true, A, B));   // now B tries to die while A lives: B released
        Assert.Equal(A.Id, g.Protected);   // only released people left: the oldest release is protected again
    }

    [Fact]
    public void Released_window_expires_and_the_survivor_can_be_protected_again()
    {
        var g = new Guard();
        Step(g, 1, false, A, B);
        Step(g, 2, true, A, B);
        Assert.Equal(B.Id, g.Protected);
        Step(g, 2 + Guard.LetThroughTicks + 1, false, A, B);
        Assert.Equal(B.Id, g.Protected);   // stable: B keeps it
        Step(g, 2 + Guard.LetThroughTicks + 2, false, A);   // B left (removed): A again
        Assert.Equal(A.Id, g.Protected);
    }

    [Fact]
    public void Let_them_die_is_never_protected_again_within_the_window()
    {
        var g = new Guard();
        Step(g, 1, false, A);
        Step(g, 2, true, A);
        g.Declined(3);
        Assert.Equal(CharacterId.None, g.Protected);
        Step(g, 4, false, A);
        Assert.Equal(CharacterId.None, g.Protected);
        Assert.Equal(CharacterId.None, g.Asking);
    }

    [Fact]
    public void Let_them_die_but_they_were_saved_protection_resumes_after_the_window()
    {
        var g = new Guard();
        Step(g, 1, false, A);
        Step(g, 2, true, A);
        g.Declined(3);
        Step(g, 3 + Guard.LetThroughTicks + 1, false, A);
        Assert.Equal(A.Id, g.Protected);
    }

    [Fact]
    public void Nobody_else_alive_after_a_decline_means_nobody_is_protected()
    {
        var g = new Guard();
        Step(g, 1, false, A, B);
        Step(g, 2, true, A, B);            // A released, B protected
        Step(g, 3, true, B);               // A died; B asked
        g.Declined(4);
        Step(g, 5, false, B);
        Assert.Equal(CharacterId.None, g.Protected);
    }

    [Fact]
    public void The_question_is_withdrawn_when_the_person_stops_dying()
    {
        var g = new Guard();
        Step(g, 1, false, A);
        Step(g, 2, true, A);
        Assert.Equal(GuardEvent.None, Step(g, 2 + Guard.RecoverTicks, false, A));
        Assert.Equal(GuardEvent.PulledThrough, Step(g, 2 + Guard.RecoverTicks + 1, false, A));
        Assert.Equal(CharacterId.None, g.Asking);
        Assert.Equal(A.Id, g.Protected);
    }

    [Fact]
    public void Death_attempts_keep_the_question_open()
    {
        var g = new Guard();
        Step(g, 1, false, A);
        Step(g, 2, true, A);
        for (long t = 3; t < 3 + 3 * Guard.RecoverTicks; t++) Assert.Equal(GuardEvent.None, Step(g, t, true, A));
        Assert.Equal(A.Id, g.Asking);
    }

    [Fact]
    public void The_question_is_dropped_when_its_person_is_gone()
    {
        var g = new Guard();
        Step(g, 1, false, A);
        Step(g, 2, true, A);
        Assert.Equal(GuardEvent.QuestionGone, Step(g, 3, false));
        Assert.Equal(CharacterId.None, g.Asking);
    }

    [Fact]
    public void After_a_rescue_attempts_are_ignored_while_the_heal_lands()
    {
        var g = new Guard();
        Step(g, 1, false, A);
        Step(g, 2, true, A);
        g.Rescued(3);
        for (long t = 4; t <= 3 + Guard.QuietTicks; t++) Assert.Equal(GuardEvent.None, Step(g, t, true, A));
        Assert.Equal(A.Id, g.Protected);
        Assert.Equal(GuardEvent.Ask, Step(g, 4 + Guard.QuietTicks, true, A));
    }

    [Fact]
    public void A_rescue_under_way_holds_the_quiet()
    {
        var g = new Guard();
        Step(g, 1, false, A);
        Step(g, 2, true, A);
        g.Rescued(3);
        g.HoldQuiet(500);
        Assert.Equal(GuardEvent.None, Step(g, 400, true, A));
        Assert.True(g.Quiet(400));
    }

    [Fact]
    public void Off_protects_nobody_but_an_open_question_keeps_its_person()
    {
        var g = new Guard();
        g.Step(1, [A], false, allowed: false);
        Assert.Equal(CharacterId.None, g.Protected);
        g.Step(2, [A], false, allowed: true);
        g.Step(3, [A], true, allowed: true);
        Assert.Equal(GuardEvent.None, g.Step(4, [A], true, allowed: false));
        Assert.Equal(A.Id, g.Protected);
    }

    [Fact]
    public void A_new_squad_member_while_asking_does_not_end_the_question()
    {
        var g = new Guard();
        Step(g, 1, false, A);
        Step(g, 2, true, A);
        Step(g, 3, true, A, B);
        Assert.Equal(A.Id, g.Asking);
        Assert.Equal(A.Id, g.Protected);
    }
}
