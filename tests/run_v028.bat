@echo off
rem 0.28 (corridor and quantity pack A, network and sheet items B), live, in a NEW unsaved METRIC drawing (DrawingN after MCPALLOW). Builds its own fixture; does not save. Output: tests\results\v028.txt
if not exist "%~dp0results" mkdir "%~dp0results"
"%~dp0..\server\.venv\Scripts\python" "%~dp0v028_live.py" > "%~dp0results\v028.txt" 2>&1
