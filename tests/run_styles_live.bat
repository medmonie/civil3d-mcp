@echo off
rem Assembly styles, alignment label styles, label style dragged state and leader, live, in a NEW unsaved METRIC drawing (DrawingN after MCPALLOW). Does not save. Output: tests\results\styles.txt
if not exist "%~dp0results" mkdir "%~dp0results"
"%~dp0..\server\.venv\Scripts\python" "%~dp0styles_live.py" > "%~dp0results\styles.txt" 2>&1
