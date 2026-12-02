@echo off
rem 0.27 (AutoCAD and style packages A-F: text / labels / alignment geometry, style editor, geometry editing, display, publish, drafting), live, in a NEW unsaved METRIC drawing (DrawingN after MCPALLOW). Saves the drawing as tests\results\v027_mcp_test_*.dwg at the end. Output: tests\results\v027.txt
if not exist "%~dp0results" mkdir "%~dp0results"
"%~dp0..\server\.venv\Scripts\python" "%~dp0v027_live.py" > "%~dp0results\v027.txt" 2>&1
