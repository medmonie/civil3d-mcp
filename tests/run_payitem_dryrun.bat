@echo off
rem Audit 0.28 L-7 probe: dry-run pay_items_set must leave no pay item behind. Run right after run_v028. Output: tests\results\payitem_dryrun.txt
"%~dp0..\server\.venv\Scripts\python" "%~dp0payitem_dryrun_probe.py" > "%~dp0results\payitem_dryrun.txt" 2>&1
