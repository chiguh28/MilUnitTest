@echo off
setlocal
cd /d "%~dp0"
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
set WPF=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\WPF
set REFS=/r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll /r:System.Xml.Linq.dll /r:"%WPF%\PresentationCore.dll" /r:"%WPF%\PresentationFramework.dll" /r:"%WPF%\WindowsBase.dll" /r:System.Xaml.dll
if not exist dist\matlab mkdir dist\matlab
if not exist obj mkdir obj
"%CSC%" /nologo /codepage:65001 /optimize+ /target:winexe /platform:x64 /out:dist\MilUnitTest.exe %REFS% src\*.cs || exit /b 1
copy /y matlab\*.m dist\matlab\ >nul
"%CSC%" /nologo /codepage:65001 /target:exe /platform:x64 /main:Tests /out:obj\Tests.exe %REFS% src\*.cs tests\*.cs || exit /b 1
obj\Tests.exe testdata\downloaded
