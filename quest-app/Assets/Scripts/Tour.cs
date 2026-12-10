using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

// The first-start tour: one step at a time on a card behind the desk (where the cue card goes), each ticked off by
// what the user does, with the control it needs pulsing. Then a check without hints: each item has to be done
// alone within CheckS, and one that isn't goes back over its guided steps and is checked again. Missed a second
// time, it is marked not done and the tour moves on, so a patient who is stuck isn't held in a loop; the laptop's
// VR tab sees the progress and each check's result (State, Results). Started on the first start, from Help, or
// from the laptop.
public class Tour
{
    public class Step
    {
        public string text;
        public Func<bool> done;
        // Makes the control this step needs pulse (Ui.Pulse); null for none
        public Action point;
        // Clears what done waits for, so a step done earlier in the tour has to be done again
        public Action start;
    }

    public class Check
    {
        // Short, for the laptop
        public string name;
        public string text;
        public Func<bool> done;
        public Action start;
        // The guided steps gone over again when this isn't done alone
        public int[] review;
    }

    const float PointEveryS = 4, DoneShownS = 6, CheckS = 60, ReviewNoteS = 3;

    public readonly Ui card;
    readonly TextMeshPro count, body;
    readonly Step[] steps;
    readonly Check[] checks;
    // Guided steps still to do, front first: the whole tour at the start, a check's review later
    readonly Queue<int> queue = new Queue<int>();
    // Per check: "" not reached, "alone", "after help", "not done"
    readonly string[] results;
    int at = -1, checkAt = -1;
    bool reviewing;
    float pointedAt, checkStartedAt, reviewNoteUntil, finishedAt = -1;

    public bool Running => at >= 0 || checkAt >= 0 || finishedAt >= 0;

    // For the laptop: each check and how it went
    public string[] Results()
    {
        var lines = new string[checks.Length];
        for (int i = 0; i < checks.Length; i++)
            lines[i] = $"{checks[i].name}: {(results[i] == "" ? "not yet" : results[i])}";
        return lines;
    }

    // For the laptop: where the tour is, "" when it isn't running
    public string State =>
        finishedAt >= 0 ? "done"
        : reviewing ? $"going over check {checkAt + 1} again"
        : at >= 0 ? $"step {at + 1} of {steps.Length}"
        : checkAt >= 0 ? $"check {checkAt + 1} of {checks.Length}"
        : "";

    // Whether the controls card at the desk is on, for the closing line
    readonly Func<bool> controlsCard;

    public Tour(Material material, Step[] steps, Check[] checks, Action<Ui> place, Func<bool> controlsCard)
    {
        this.steps = steps;
        this.controlsCard = controlsCard;
        this.checks = checks;
        results = new string[checks.Length];
        card = new Ui(material, false);
        var page = card.AddPage("");
        card.Section(page, "Getting started");
        count = card.Paragraph(page, "", 0.011f, true);
        body = card.Paragraph(page, "", 0.016f, false, 4);
        card.Buttons(page, ("Skip this step", Skip), ("End the tour", End));
        card.Show(page);
        place(card);
        card.Close();
    }

    public void Start()
    {
        End();
        for (int i = 0; i < results.Length; i++) results[i] = "";
        for (int i = 0; i < steps.Length; i++) queue.Enqueue(i);
        card.root.gameObject.SetActive(true);
        NextStep();
    }

    public void End()
    {
        at = checkAt = -1;
        finishedAt = -1;
        reviewing = false;
        queue.Clear();
        card.Close();
    }

    void NextStep()
    {
        at = -1;
        pointedAt = -PointEveryS;
        if (queue.Count > 0)
        {
            at = queue.Dequeue();
            steps[at].start?.Invoke();
            return;
        }
        // Out of guided steps: the check from its start, or the one just gone over again
        if (reviewing)
        {
            reviewing = false;
            StartCheck();
        }
        else if (checkAt < 0) NextCheck();
    }

    void NextCheck()
    {
        checkAt++;
        if (checkAt >= checks.Length)
        {
            checkAt = -1;
            finishedAt = Time.time;
            return;
        }
        StartCheck();
    }

    void StartCheck()
    {
        checks[checkAt].start?.Invoke();
        checkStartedAt = Time.time;
    }

    // Not done alone in time, or skipped: its guided steps again, then the same check; the second time, on to the next
    void Review()
    {
        if (results[checkAt] == "after help")
        {
            results[checkAt] = "not done";
            NextCheck();
            return;
        }
        results[checkAt] = "after help";
        reviewing = true;
        reviewNoteUntil = Time.time + ReviewNoteS;
        foreach (int i in checks[checkAt].review) queue.Enqueue(i);
        NextStep();
    }

    void Skip()
    {
        if (at >= 0) NextStep();
        else if (checkAt >= 0) Review();
    }

    // Returns true when a step was just done, for a sound
    public bool Update()
    {
        if (!Running) return false;
        if (finishedAt >= 0)
        {
            count.text = "";
            bool alone = Array.TrueForAll(results, r => r == "alone");
            body.text = (alone ? "All done, everything without help. " : "All done. ") + "Help in the menu has it again" +
                        (controlsCard() ? ", and the controls card at the desk's corner." : ".");
            if (Time.time - finishedAt > DoneShownS) End();
            return false;
        }
        if (at >= 0)
        {
            var step = steps[at];
            count.text = !reviewing ? $"STEP {at + 1} / {steps.Length}"
                : Time.time < reviewNoteUntil ? "LET'S GO OVER THAT ONE AGAIN" : "ONCE MORE, WITH HINTS";
            body.text = step.text;
            if (step.done())
            {
                NextStep();
                return true;
            }
            if (step.point != null && Time.time - pointedAt > PointEveryS)
            {
                pointedAt = Time.time;
                step.point();
            }
            return false;
        }
        var check = checks[checkAt];
        float left = CheckS - (Time.time - checkStartedAt);
        count.text = $"ON YOUR OWN: CHECK {checkAt + 1} / {checks.Length}, NO HINTS" + (left < 15 ? $", {left:0} S" : "");
        body.text = check.text;
        if (check.done())
        {
            if (results[checkAt] == "") results[checkAt] = "alone";
            NextCheck();
            return true;
        }
        if (left <= 0) Review();
        return false;
    }
}
