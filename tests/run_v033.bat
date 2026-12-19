@echo off
rem 0.33 assemblies (edit / parameters / import), corridor overrides, surface_set, frequency switches, corridor surface codes, property_set additions, read_batch, live, in a NEW unsaved METRIC drawing (DrawingN after MCPALLOW). Output: tests\results\v033.txt
if not exist "%~dp0results" mkdir "%~dp0results"
"%~dp0..\server\.venv\Scripts\python" "%~dp0v033_live.py" > "%~dp0results\v033.txt" 2>&1
