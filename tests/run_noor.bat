@echo off
rem Noor's patches as merged (area and centroid of closed polylines, vertical-geometry band rows re-added), live, in a NEW unsaved metric drawing (DrawingN after MCPALLOW). Output: tests\results\noor.txt
if not exist "%~dp0results" mkdir "%~dp0results"
"%~dp0..\server\.venv\Scripts\python" "%~dp0noor_live.py" > "%~dp0results\noor.txt" 2>&1
