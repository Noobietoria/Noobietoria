#!/usr/bin/env bash
# Build libnoobluau.so (Linux). Cần g++ và mã nguồn Luau (https://github.com/luau-lang/luau).
# Cách dùng:  LUAU_SRC=/duong/dan/luau ./build.sh
set -e
: "${LUAU_SRC:?Hãy đặt LUAU_SRC=<thư mục clone luau>}"
SRC="$LUAU_SRC/VM/src/*.cpp $LUAU_SRC/Compiler/src/*.cpp $LUAU_SRC/Ast/src/*.cpp $LUAU_SRC/Common/src/*.cpp $LUAU_SRC/Bytecode/src/*.cpp ./noobluau.cpp"
INC="-I$LUAU_SRC/VM/include -I$LUAU_SRC/VM/src -I$LUAU_SRC/Compiler/include -I$LUAU_SRC/Ast/include -I$LUAU_SRC/Common/include -I$LUAU_SRC/Bytecode/include"
mkdir -p bin
g++ -std=c++17 -O2 -shared -fPIC $INC $(ls $SRC) -o bin/libnoobluau.so -static-libstdc++ -static-libgcc
strip bin/libnoobluau.so
echo "Đã build bin/libnoobluau.so"
