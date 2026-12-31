# Progress entries

Each feature or PR adds **one** new file here: `progress/YYYY-MM-DD-<slug>.md`
(lowercase letters, digits, hyphens). Parallel PRs add different files, so they
never conflict and never renumber.

The numbered lists in [`../PROGRESS.md`](../PROGRESS.md) are closed; put new
feature sections and design choices here instead. Design choice ids are
`<slug>.1`, `<slug>.2`, ... (unique by construction because `<slug>` is the
filename's slug). `tools/check-progress.sh` checks filenames and choice ids.

## Template

```markdown
# Short feature title

One-line summary of what landed and why.

- [x] Key change (`path/to/file.cs`): brief note.
- [x] Tests / verification: what passed.

## Design choices

- `<slug>.1` **Short title.** Choice made where the docs were silent or ambiguous.
- `<slug>.2` **Short title.** ...
```
