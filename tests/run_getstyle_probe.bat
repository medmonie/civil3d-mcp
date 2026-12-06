@echo off
rem Probe: which get_style kind stops Civil 3D. Read-only. Output: tests\results\getstyle_probe.txt
"%~dp0..\server\.venv\Scripts\python" "%~dp0getstyle_probe.py" %1 > "%~dp0results\getstyle_probe.txt" 2>&1
