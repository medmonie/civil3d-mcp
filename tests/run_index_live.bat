@echo off
rem 0.28.2 live: the real stdio MCP server against Civil 3D (index description, help by group, refused names, dry-run edit). NEW unsaved DrawingN after MCPALLOW; changes nothing. Output: tests\results\index_live.txt
if not exist "%~dp0results" mkdir "%~dp0results"
"%~dp0..\server\.venv\Scripts\python" "%~dp0index_live.py" > "%~dp0results\index_live.txt" 2>&1
