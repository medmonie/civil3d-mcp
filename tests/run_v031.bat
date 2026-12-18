@echo off
rem 0.31 file exchange (DWG / DXF versions and selection, drawing_import, LandXML round trip, CSV tables, DWF, shapefile, etransmit), live, in a NEW unsaved METRIC drawing (DrawingN after MCPALLOW). Saves the drawing as tests\results\v031_mcp_test_*.dwg midway. Output: tests\results\v031.txt
if not exist "%~dp0results" mkdir "%~dp0results"
"%~dp0..\server\.venv\Scripts\python" "%~dp0v031_live.py" > "%~dp0results\v031.txt" 2>&1
