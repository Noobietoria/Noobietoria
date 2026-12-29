@echo off
REM Build noobluau.dll cho Windows. Can MSVC hoac mingw-w64 (x86_64-w64-mingw32-g++-posix).
REM Cach dung: set LUAU_SRC=C:\duong\dan\luau && build.cmd
if not defined LUAU_SRC (echo Hay dat LUAU_SRC & exit /b 1)
setlocal
set SRC=
for %%f in ("%LUAU_SRC%\VM\src\*.cpp" "%LUAU_SRC%\Compiler\src\*.cpp" "%LUAU_SRC%\Ast\src\*.cpp" "%LUAU_SRC%\Common\src\*.cpp" "%LUAU_SRC%\Bytecode\src\*.cpp" ".\noobluau.cpp") do call set SRC=%%SRC%% %%f
set INC=-I"%LUAU_SRC%/VM/include" -I"%LUAU_SRC%/VM/src" -I"%LUAU_SRC%/Compiler/include" -I"%LUAU_SRC%/Ast/include" -I"%LUAU_SRC%/Common/include" -I"%LUAU_SRC%/Bytecode/include"
if not exist bin mkdir bin
x86_64-w64-mingw32-g++-posix -std=c++17 -O2 -shared %INC% %SRC% -o bin/noobluau.dll -static
if errorlevel 1 (echo Build that bai & exit /b 1)
echo Da build bin/noobluau.dll
