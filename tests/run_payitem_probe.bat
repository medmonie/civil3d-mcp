@echo off
rem Probe: pay items on a corridor code with the shipped CSI pay item file, on the drawing left open by run_v028. Output: tests\results\payitem_probe.txt
"%~dp0..\server\.venv\Scripts\python" "%~dp0payitem_probe.py" > "%~dp0results\payitem_probe.txt" 2>&1
