@echo off
rem 0.25 on the WaterGEMS sample (import tags, objectDescription, model_compare watergems), live, right after run_watergems.bat in the same drawing. Output: tests\results\v025_water.txt
if not exist "%~dp0results" mkdir "%~dp0results"
"%~dp0..\server\.venv\Scripts\python" "%~dp0v025_water_live.py" > "%~dp0results\v025_water.txt" 2>&1
