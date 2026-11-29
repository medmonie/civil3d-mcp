@echo off
rem 0.25 (#8 model_compare, #6 band_table_refresh, #19 qa_checks, small API closures), live, in a NEW unsaved METRIC drawing (DrawingN after MCPALLOW). Output: tests\results\v025.txt
if not exist "%~dp0results" mkdir "%~dp0results"
"%~dp0..\server\.venv\Scripts\python" "%~dp0v025_live.py" > "%~dp0results\v025.txt" 2>&1
