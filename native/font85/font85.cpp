#define FONT85_BUILD
#include "font85.h"

HFONT WINAPI Dnf85CreateFontW(int height, int width, int escapement, int orientation,
    int weight, DWORD italic, DWORD underline, DWORD strikeout, DWORD /*charset*/,
    DWORD outputPrecision, DWORD clipPrecision, DWORD quality, DWORD pitchAndFamily,
    LPCWSTR /*face*/) {
    if (weight == FW_THIN && height == 13) {
        height = 12;
    } else if (weight == FW_SEMIBOLD) {
        height = 17;
        width = 0;
        weight = FW_THIN;
    }
    return CreateFontW(height, width, escapement, orientation, weight, italic, underline,
        strikeout, GB2312_CHARSET, outputPrecision, clipPrecision, quality, pitchAndFamily,
        L"SimSun");
}

BOOL WINAPI Dnf85TextOutW(HDC dc, int x, int y, LPCWSTR text, int count) {
    // The original display conversion passes long runs and empty input directly to GDI.
    if (!text || count <= 0 || count > 2048) return TextOutW(dc, x, y, text, count);

    const LCID locale = MAKELCID(MAKELANGID(LANG_CHINESE, SUBLANG_CHINESE_SIMPLIFIED), SORT_DEFAULT);
    int size = LCMapStringW(locale, LCMAP_SIMPLIFIED_CHINESE, text, count, nullptr, 0);
    if (!size) return TextOutW(dc, x, y, text, count); // Preserve the original text on conversion failure.
    auto converted = static_cast<wchar_t*>(HeapAlloc(GetProcessHeap(), 0, size * sizeof(wchar_t)));
    if (!converted) {
        SetLastError(ERROR_NOT_ENOUGH_MEMORY);
        return FALSE;
    }
    int length = LCMapStringW(locale, LCMAP_SIMPLIFIED_CHINESE, text, count, converted, size);
    if (length && converted[length - 1] == L'\0') --length;
    for (int i = 0; i < length; ++i) {
        switch (converted[i]) {
        case L'\u5f8c': converted[i] = L'\u540e'; break;
        case L'\u65bc': converted[i] = L'\u4e8e'; break;
        case L'\u58f9': converted[i] = L'\u4e00'; break;
        }
    }
    // The historical renderer draws the input when conversion yields no display text.
    BOOL drawn = length ? TextOutW(dc, x, y, converted, length) : TextOutW(dc, x, y, text, count);
    DWORD error = GetLastError();
    HeapFree(GetProcessHeap(), 0, converted);
    if (!drawn) SetLastError(error);
    return drawn;
}
