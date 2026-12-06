@echo off
rem Every Civil 3D style kind through list_styles / get_style / label_style_edit / style_set / style_display_set, live, in a NEW unsaved METRIC drawing (DrawingN after MCPALLOW). Does not save. Output: tests\results\style_kinds.txt
if not exist "%~dp0results" mkdir "%~dp0results"
"%~dp0..\server\.venv\Scripts\python" "%~dp0style_kinds_live.py" > "%~dp0results\style_kinds.txt" 2>&1
