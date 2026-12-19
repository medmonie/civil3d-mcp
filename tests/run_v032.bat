@echo off
rem 0.32 COGO bulk / renumber / point groups / description keys, TIN bulk, bounded volumes, slope, parts_set, cover check, bulk setters, live, in a NEW unsaved METRIC drawing (DrawingN after MCPALLOW). Output: tests\results\v032.txt
if not exist "%~dp0results" mkdir "%~dp0results"
"%~dp0..\server\.venv\Scripts\python" "%~dp0v032_live.py" > "%~dp0results\v032.txt" 2>&1
