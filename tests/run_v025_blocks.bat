@echo off
rem #18 block attribute round trip with the title block of "..\..\Drawing with title block attribute\*.dwg" (read, not opened), live in a NEW unsaved drawing (DrawingN after MCPALLOW). Output: tests\results\v025_blocks.txt
if not exist "%~dp0results" mkdir "%~dp0results"
"%~dp0..\server\.venv\Scripts\python" "%~dp0v025_blocks_live.py" > "%~dp0results\v025_blocks.txt" 2>&1
