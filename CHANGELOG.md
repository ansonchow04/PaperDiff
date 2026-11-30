# Changelog

All notable changes to PaperDiff are documented here.

## [0.1.0] - 2026-11-30

Initial public MVP.

### Added

- WPF three-pane diff UI with a single virtualized list for synchronized old/new scrolling.
- DOCX reader: paragraphs, styles, titles/headings, abstract, captions, references, tables,
  images, OMML equations, footnotes/endnotes, fields (Zotero/EndNote/cross-references), comments,
  tracked changes (accepted view), headers/footers detection, and explicit unsupported-element
  notices.
- Deterministic paragraph alignment with exact anchors, section-aware DP pairing, and paragraph
  move detection.
- English word-level and Chinese character-level inline Myers diff; formatting-only changes and
  inline object changes.
- Table row/cell comparison with structure changes.
- Options for whitespace, line breaks/page breaks, formatting, fields, footnotes, tables, and moves.
- Search, category/section filters, only-changes mode with configurable context, previous/next
  navigation, font sizing, light/dark themes.
- Review status, copy-before/after, Markdown and standalone HTML report export.
- Native Word Track Changes export via Docxodus, with library-level accept/reject verification and
  compatibility warnings; no Microsoft Word required.
- CLI: `inspect`, `compare`, `report`, `redline`, `benchmark`.
- 32 automated tests and generated academic-paper fixtures.
- Portable self-contained `win-x64` single-file release and CMD build/test wrappers.
- Documentation: architecture, research/licensing, testing, performance, Word validation, user guide.

### Known limitations

- Idle memory is approximately 204–207 MB working set / 116 MB private on the test machine, above
  the initial <100 MB optimization goal.
- Headers/footers, comment bodies, page layout, chart internals, and formula rendering are not
  compared in the core engine; these limitations are surfaced explicitly.
- Test coverage is synthetic and primarily Chinese/English; broad publisher-specific DOCX
  variations are not exhaustively tested.
- Release binaries are not code-signed.
