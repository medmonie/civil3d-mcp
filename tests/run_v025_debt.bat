@echo off
rem Live tests owed since 0.24 (crossing pressure labels, split profile views, #18 block attributes), in the WaterGEMS test copy after run_watergems.bat. Output: tests\results\v025_debt.txt
if not exist "%~dp0results" mkdir "%~dp0results"
"%~dp0..\server\.venv\Scripts\python" "%~dp0v025_debt_live.py" > "%~dp0results\v025_debt.txt" 2>&1
