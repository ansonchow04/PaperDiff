# Third-Party Notices

PaperDiff 的自包含发行版包含以下第三方软件。各组件的版权归其作者所有，使用其各自许可证。

## Runtime and library dependencies

### .NET Runtime

- Project: https://github.com/dotnet/runtime
- License: MIT
- Copyright: .NET Foundation and Contributors
- Included in the self-contained single-file build.

### DocumentFormat.OpenXml SDK

- Project: https://github.com/dotnet/Open-XML-SDK
- License: MIT
- Copyright: Microsoft Corporation / .NET Foundation
- Used for DOCX parsing.

### Docxodus

- Project: https://github.com/JSv4/Docxodus
- License: MIT
- Copyright: OpenXmlPowerTools Authors, JSv4
- Used for native Word Track Changes generation and revision accept/reject.

### SkiaSharp / Skia

- Project: https://github.com/mono/SkiaSharp
- SkiaSharp license: MIT
- Skia license: BSD-3-Clause
- Copyright: Microsoft Corporation and Google Inc. contributors
- Included as a transitive native dependency of Docxodus.

## MIT License text

The following MIT-licensed components are used under this text:

```text
MIT License

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

## Skia BSD-3-Clause text

```text
Copyright 2011 Google Inc.

Redistribution and use in source and binary forms, with or without
modification, are permitted provided that the following conditions are
met:

   * Redistributions of source code must retain the above copyright
notice, this list of conditions and the following disclaimer.
   * Redistributions in binary form must reproduce the above
copyright notice, this list of conditions and the following disclaimer
in the documentation and/or other materials provided with the
distribution.
   * Neither the name of Google Inc. nor the names of its
contributors may be used to endorse or promote products derived from
this software without specific prior written permission.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS
"AS IS" AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT
LIMITED TO, THE IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR
A PARTICULAR PURPOSE ARE DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT
OWNER OR CONTRIBUTORS BE LIABLE FOR ANY DIRECT, INDIRECT, INCIDENTAL,
SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES (INCLUDING, BUT NOT
LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES; LOSS OF USE,
DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND ON ANY
THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT
(INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE
OF THIS SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.
```

## Development/test-only dependencies

The following are not included in the PaperDiff application distribution:

- xUnit, Microsoft.NET.Test.Sdk, coverlet.collector.
- Python 3, python-docx, Pillow, lxml (only for generating test fixtures).
- Microsoft Word (only used for the independent Track Changes validation; not redistributed and not required at runtime).

## Research-only projects

- WinMerge (GPLv2): interaction inspiration only; no code copied or linked.
- docx-diff (MIT), Python-Redlines (MIT), tschnorpfeil/docdiff (MIT): research only; no code copied.
- DiffPlex (Apache-2.0): evaluated but not used as a dependency.

## Trademarks

Microsoft, Word, Windows and .NET are trademarks of Microsoft Corporation. PaperDiff is not affiliated with or endorsed by Microsoft.
