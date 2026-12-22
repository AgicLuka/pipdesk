@echo off
setlocal
cd /d "%~dp0"
set "CSC=%SystemRoot%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
set "FLAGS=/nologo /optimize+ /platform:anycpu /warnaserror+ /utf8output /codepage:65001 /r:System.Web.Extensions.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Runtime.Serialization.dll /r:System.Net.Http.dll /r:WindowsBase.dll /r:System.Xaml.dll /r:PresentationCore.dll /r:PresentationFramework.dll /lib:%SystemRoot%\Microsoft.NET\Framework\v4.0.30319\WPF /resource:src\Themes.json,Themes.json"
set "FLAGS=%FLAGS% /resource:src\Dashboard.xaml,Dashboard.xaml"
if not exist preview mkdir preview
"%CSC%" %FLAGS% /target:exe /main:Acceptance /out:preview\Tests.exe src\*.cs tests\Acceptance.cs || exit /b 1
preview\Tests.exe || exit /b 1
"%CSC%" %FLAGS% /target:exe /main:DisplayCheck /out:preview\DisplayCheck.exe src\*.cs tests\DisplayCheck.cs || exit /b 1
"%CSC%" %FLAGS% /target:exe /main:SourceCheck /out:preview\SourceCheck.exe src\*.cs tests\SourceCheck.cs || exit /b 1
"%CSC%" %FLAGS% /target:winexe /main:PipDesk.Program /win32icon:preview\Pip.ico /out:PipDesk.exe src\*.cs || exit /b 1
echo Built PipDesk.exe
"%CSC%" %FLAGS% /target:exe /main:PanelCheck /out:preview\PanelCheck.exe src\Screen.cs tests\PanelCheck.cs || exit /b 1
"%CSC%" %FLAGS% /target:exe /main:DashboardCheck /out:preview\DashboardCheck.exe src\*.cs tests\DashboardCheck.cs || exit /b 1
