# Changelog

All notable changes to PaperDiff are documented here.

## [0.2.0] - 2026-12-01

Rich body rendering and full-document reading.

### Added

- Reader display modes: full text (default), changes only, and changes with configurable context.
- Paper-like centered reader layout with continuous page surfaces, gutter, page borders, and
  constrained body width on both sides.
- Structured table rendering from the DOCX table grid: relative column widths, row/column spans,
  vertical merges, explicit borders, shading, cell alignment, header rows, and horizontal scrolling
  for wide tables.
- Inline body image rendering: embedded image bytes and display dimensions are read from DOCX,
  decoded lazily, and rendered in place with visible add/delete/replace/resize/move badges.
- Image size-change detection in both paragraph inline diff and table-cell object signatures.
- Explicit placeholder cards for unsupported or unavailable objects (charts, equations, text boxes,
  OLE objects, external/corrupt images, nested tables) instead of silent omission.
- New rendering documentation and acceptance checklist in `docs/RENDERING.md`.

### Changed

- Default view is now full text; existing diff navigation, synchronized scrolling, outline, change
  list, review state, and exports are preserved.
- Image-only paragraphs include their object signatures in block alignment keys.
- Version bumped to 0.2.0.

### Fixed

- `scripts/build.ps1` is now ASCII-only so Windows PowerShell 5.1 no longer misreads its Chinese
  string literals as ANSI and fails with parser errors.
- Removed the xUnit analyzer warning around `Assert.Single` in parser tests.

### Tests

- 33 automated tests, including image-bytes/display-size parsing and image-resize diff coverage.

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
