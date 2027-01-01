@echo off
rem Build novideo_srgb with VS Build Tools MSBuild
set MSBUILD=D:\Microsoft Visual Studio\2022\BuildTools\MSBuild\Current\Bin\MSBuild.exe
"%MSBUILD%" "D:\AI_agent\novideo_srgb\novideo_srgb.sln" /p:Configuration=Release /p:Platform=x64 /p:FrameworkPathOverride="D:\AI_agent\tools\ref48\build\.NETFramework\v4.8" /m /v:m /nologo
