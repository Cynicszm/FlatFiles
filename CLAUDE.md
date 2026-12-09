# Instructions for Claude

## Language

Write in simplified technical English. This applies to code comments, commit messages, pull request
descriptions, `CHANGELOG.md`, `README.md` and `Conventions.md`.

- Write short sentences. Put one idea in each sentence.
- Use the active voice. Write "the reader skips the record", not "the record is skipped".
- Use simple tenses. Prefer the present tense.
- Use one word for one meaning. Do not use a second word for the same thing.
- Do not use idioms, metaphors or figures of speech. Write "this is a mistake that is easy to make",
  not "this is a trap".
- Keep paragraphs short. Put one topic in each paragraph.
- Write the fact and the measurement. Do not write the story of how you found it.

The reason is that readers of this repository are not all native speakers of English, and a translation
tool gives a better result with simple sentences.

Text written before this rule does not follow it. Correct that text when you edit it for another
reason. Do not rewrite it only for style.

## Conventions

`Conventions.md` holds the rules for this repository: the target framework and language level, spelling,
formatting, naming, comments, commits, tests, coverage, the integration check, versions and
documentation. Read it before you change code or documentation. The `Language` section above is also in
that file.

Two rules in it are easy to miss:

- `Microsoft.CodeAnalysis.CSharp` is a floor and not a dependency to keep current. The source generator
  is in the package, so this version is the oldest compiler that can load it. A newer version makes the
  generator fail to load on a consumer machine, with a warning and a successful build.
- Package validation runs against `PackageValidationBaselineVersion`. A public API change that fails it
  must be declared in the same pull request.
