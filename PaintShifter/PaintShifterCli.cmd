@echo off
rem PaintShifter in the terminal: waits until it is done and shows all output.
rem Example: PaintShifterCli convert D:\Sprites --to png --scale 4
dotnet "%~dp0PaintShifter.dll" %*
