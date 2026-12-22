# Third-Party Notices

Original E-Detection work in this revision is distributed under the [MIT + NO CLAUDE License (MITNC-1.0)](../LICENSE). The desktop packages also include
third-party components listed below. This file is provided for attribution and does not change the
license terms of those components.

## Redistributed with the desktop application

| Component | License | Project |
| --- | --- | --- |
| .NET runtime (self-contained publish) | MIT | https://github.com/dotnet/runtime |
| Microsoft Windows App SDK | Microsoft Software License Terms (redistributable) | https://github.com/microsoft/WindowsAppSDK |
| CommunityToolkit.Mvvm | MIT | https://github.com/CommunityToolkit/dotnet |
| CommunityToolkit.WinUI.Controls.SettingsControls | MIT | https://github.com/CommunityToolkit/Windows |
| Microsoft.Extensions.DependencyInjection | MIT | https://github.com/dotnet/runtime |
| Microsoft.Extensions.Hosting | MIT | https://github.com/dotnet/runtime |
| WinUIEx | MIT | https://github.com/dotmorten/WinUIEx |
| GitHub Octicons (mark-github path data) | MIT | https://github.com/primer/octicons |

The published package is self-contained, so the .NET runtime and Windows App SDK binaries are
included in the installer payload.

GitHub and the Octocat logo are trademarks of GitHub, Inc. The Octocat path is used only as a
repository-link identifier; it is not the E-Detection product logo and does not imply endorsement.

## Used to build or test the project

| Component | License | Project |
| --- | --- | --- |
| Microsoft.SourceLink.GitHub | MIT | https://github.com/dotnet/sourcelink |
| Microsoft.Windows.SDK.BuildTools | Microsoft Software License Terms | https://aka.ms/WinSDKProjectURL |
| xunit.v3 | Apache-2.0 | https://github.com/xunit/xunit |
| Inno Setup | Inno Setup License | https://jrsoftware.org/isinfo.php |

These build and test dependencies are not part of the installed application payload.

## MIT License text

The MIT-licensed components above are used under the following terms:

```text
MIT License

Copyright (c) .NET Foundation and Contributors
Copyright (c) Morten Nielsen
Copyright (c) GitHub, Inc.
Copyright (c) E-Detection contributors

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

The Apache-2.0 and Microsoft license texts are available from the project links above and from the
license files shipped with the corresponding NuGet packages.
