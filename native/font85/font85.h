#pragma once
#include <windows.h>

#ifdef FONT85_BUILD
#define FONT85_API __declspec(dllexport)
#else
#define FONT85_API __declspec(dllimport)
#endif

#ifdef __cplusplus
extern "C" {
#endif

FONT85_API HFONT WINAPI Dnf85CreateFontW(int height, int width, int escapement,
    int orientation, int weight, DWORD italic, DWORD underline, DWORD strikeout,
    DWORD charset, DWORD outputPrecision, DWORD clipPrecision, DWORD quality,
    DWORD pitchAndFamily, LPCWSTR face);
FONT85_API BOOL WINAPI Dnf85TextOutW(HDC dc, int x, int y, LPCWSTR text, int count);

#ifdef __cplusplus
}
#endif
