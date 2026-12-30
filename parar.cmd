@echo off
taskkill /f /im JarvisDesktop.exe >nul 2>&1 && echo Painel desligado. || echo O painel nao estava ligado.
