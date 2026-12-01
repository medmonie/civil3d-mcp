@echo off
rem 0.26 (section / profile / other labels, #37 sheet index, #47 fit-to-paper PDF, crossing labels), live, in a NEW unsaved METRIC drawing (DrawingN after MCPALLOW). Output: tests\results\v026.txt
if not exist "%~dp0results" mkdir "%~dp0results"
"%~dp0..\server\.venv\Scripts\python" "%~dp0v026_live.py" > "%~dp0results\v026.txt" 2>&1
