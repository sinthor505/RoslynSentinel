# Reference: asking the owner questions (AskUserQuestion)

**Status:** CURRENT 2026-12-08. Owner preferences from 2026-11-24 to 2026-11-27; not tied to code.

## Purpose
Read before asking the owner anything beyond a simple choice. The `plan-design` and `todo-review` skills
build most of this in.

## How it works
The dialog in the owner's VS Code is not resizable and flattens text (no newlines, no formatting).

- One topic per question (two only if both are small); more questions beat one overloaded question.
- Architecture, behaviour, wire shape or test strategy: write the question, evidence, each option with an
  example and its implications, and a recommendation in chat first (one heading per question), then ask
  with short labels pointing back ("Q4: option B").
- Chat text and the dialog go in separate turns: the dialog hides text written in the same turn
  (https://github.com/anthropics/claude-code/issues/80576). End the turn after the write-up; ask on the
  next one, or let the owner answer in chat.
- Tag each option label with effort S/M/L/DS (scale: `plan-writer` skill section 3a). Omit when options
  cost the same or the choice is wording; show deferred cost as `[S now, M later]`.

## Usage
Chains of dependent questions:
- One decision per number, with stable labels; no lettered sub-parts settled by one "as recommended".
- Consequences go in the option label.
- Write "options assume Q2 = A; still needs your answer", and "Reopens Qn" when it does.
- One topic group per round, with a combinations table and a "design so far" snapshot.
- Ask every exception explicitly; never infer an approval from another answer.

## Gotchas
- When the owner questions a wording choice by citing a general principle ("is that too much guidance?"),
  do not silently swap the wording. Say why the original was chosen, name the tradeoff in the alternative,
  propose a middle ground, and ask with concrete preview text for each candidate. Clear-cut corrections
  are just fixed.
