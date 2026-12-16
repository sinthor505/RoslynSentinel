# Reference: asking the owner questions

**Status:** CURRENT 2026-12-15. Owner preferences, 2026-11-24 to 2026-12-15; not tied to code.

## Purpose
How to decide whether to ask, how to write the question and how to record the answer. This is the only
home for these rules: `plan-design`, `implement-plan`, `todo-review`, `todo-punchlist` and
`coordinate-run` point here. Read it before asking anything beyond a simple choice.

## How it works

### Ask, or decide and report?

Decide it yourself and list it in the report when:
- it changes wire shape, text, goldens or behaviour **toward the target state** of the plan or its parent.
  There are no external users, and models have no expectations of the output;
- the options differ only in how many call sites or tests change: take the more correct design;
- it is low-risk and reversible, or an edge case a caller is unlikely to hit (CLAUDE.md, Mission).

Ask when:
- the target state does not settle the direction, or the choice would change it;
- information is lost for good, not just until a later phase;
- it contradicts an earlier owner decision, or changes the plan's scope;
- a layer boundary, shared DTO or wire shape is chosen that no plan describes yet.

### Before writing the question

- **Evidence first.** Use real output, the real shape and, for a tool route, a probe. Never ask about an
  effect you could have observed.
- **Look for the missing option.** Include the cleanest design whatever its size, and any change that would
  make the question unnecessary. Also include a hybrid of two options or of two earlier owner choices
  (for example "keep both, generate one from the other"). Recommend the cleanest one unless you can say
  what it costs that is not just call sites or test edits.
- **Generated, not hand-maintained.** For every list, baseline, inventory, ID or tracking record an option
  adds, ask whether a test, script, analyzer or reflection can produce it, and prefer that to upkeep by hand.

### Question format

Write this in the chat, one heading per question. Leave out a line only when it does not apply.

```
Q6. <the question in one sentence>
Relates to:  <the earlier decision, in words>
State:       interim until <phase> | end state. The end state is <...>
Where:       <layer or component>; <engine -> service -> tool -> wire>, with the affected fields
Today:       <real shape or output>
Option A:    <shape after, with an example>
             lost / moved / restored by <phase>; how hard to undo; effort
Option B:    ...
Recommend:   <option and why; if it is not the cleanest, why not>
```

- **State.** When a larger plan replaces the result later, say so and name the phase, so an interim
  compromise is not judged as a final design.
- **Where, Today and the shape after** are required for every DTO, plumbing or wire question: show the
  fields, not only the type names. A question that names a type, a hierarchy or a table of kinds shows the
  base type, the key fields and how a value is built or set. A compact group of questions still carries them.
- **Consequences.** Say whether information is gone for good, moved, or supplied by a later phase.
- **No bare labels.** Never write "Q8 (affects D3)". Write "Q8, which search results list first. Relates to
  the decision that services never name tools (D3)".
- Effort tag S/M/L/DS per option (`plan-writer` skill, section 3a). Omit it when options cost the same;
  show deferred cost as `[S now, M later]`.

### The dialog

`AskUserQuestion` in the owner's VS Code is narrow, not resizable, and drops newlines and formatting.
- **Simple choice** (a name, a yes/no, two short options): ask in the dialog directly.
- **Anything else:** post the write-up and end the turn. Ask on the next turn with short labels that point
  back and say what they mean ("Q4: keep the field"), or take the answer from the chat. The dialog hides
  chat text from its own turn (https://github.com/anthropics/claude-code/issues/80576).
- Up to 4 questions per call, grouped by topic, recommended option first and labelled "(Recommended)".
- Question text stands alone: the number, the subject and what the choice decides.
- An option that accepts a checklist exception, cuts scope or defers work says so in its label.

### Numbering and dependencies

- One decision per number, never lettered sub-parts. "As recommended" settles only the questions shown in
  that message, each with its own recommendation. Ask every exception explicitly.
- Say when a question affects later ones. For a dependent question write "the options below assume Q2 = A;
  this still needs your answer". Write "settled by Q2 = A" only when the earlier answer decides it.
- A question that changes an earlier decision says "Reopens Q2", restates that decision in words and lists
  what changes downstream.

### Recording the answer

Restate the choice in words, with the date and one line of why: "Q6: services never name tools, because
they are a library", not "Q6 = A". Later text uses the same words.

### Step back instead of asking again

Stop the question series when one of these happens:
- a settled decision is reopened a second time;
- your recommendation on the same question changes twice;
- two rounds in a row open more questions than they close.

Then write in the chat: the goal, which constraints are hard requirements and which are only aims, the
constraint that causes the trouble, and the simplest design if that constraint were dropped. Recommend one
way forward.

### Direction check

Compare the decisions so far with the plan's "Original intent" and the parent's target state. When to run it
is in the skill that uses it.

- **Timing.** Post it in the same message as any question that changes a shared type, a wire code or an
  earlier decision, so the owner answers both together. The final one comes before the plan is approved or
  committed, never after.
- **Growth is not drift** when it is related work: improvements, bugs or functionality the design touches
  anyway. List it and continue. Drift is unrelated functionality, or a design that loses its focus: recommend
  a split.

No drift gets one line ("Direction check: no change of direction"). Otherwise:

```
Direction check: the design has moved from the original intent.
Original:    <goal or parent target, in words>
Now:         <what the decisions so far add up to>
Caused by:   <the decisions, in words>
Gain / cost: <...>
To realign:  <which decisions change, and to what>
Recommend:   realign | accept and update the larger plan | split into its own plan
```

Only the owner changes the original intent or a target state.

## Gotchas
- When the owner questions a wording choice by citing a general principle ("is that too much guidance?"),
  do not silently swap the wording. Say why the original was chosen, name the tradeoff in the alternative,
  propose a middle ground, and ask with concrete preview text for each candidate. Clear-cut corrections
  are just fixed.
