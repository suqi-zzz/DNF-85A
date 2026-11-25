#include <windows.h>
#include <io.h>
#include <fcntl.h>
#include <cstdint>
#include <cstdio>
#include <cstdlib>
#include <string>
#include <vector>

// This executable hosts the 32-bit Windows SDK ABI on private stdin/stdout pipes.
// Each process owns one authenticated game connection and one SDK user.
namespace {
enum Operation : uint8_t { check_down = 1, wrap, unwrap, callback, antibot };
enum Reply : uint8_t { ready = 1, plain, listed, data, consumed, rejected, notify_dp, notify_antibot };

void reply(Reply type, const unsigned char* buffer = nullptr, uint32_t size = 0) {
    if (std::fwrite(&type, 1, 1, stdout) != 1 || std::fwrite(&size, 4, 1, stdout) != 1 ||
        (size && std::fwrite(buffer, 1, size, stdout) != size) || std::fflush(stdout)) std::exit(9);
}

struct Business {
    explicit Business(uint32_t account) : account(account) {}
    uint32_t account;
    virtual int SendBuffertoClient(int kind, int, int, unsigned who, unsigned char* buffer, short size) {
        if (who != account || !buffer || size <= 0) return -1;
        reply(kind ? notify_dp : notify_antibot, buffer, size);
        return 0;
    }
    // End this local session if the installed SDK requests a policy action.
    virtual int PunishClient(int, int, unsigned, int, void*, char*) { std::exit(31); }
    virtual int ProcessProtectMsg(void*) { std::exit(32); }
};

struct UserInfo { char name[64]; int user; unsigned server_ip, client_ip; };
struct Sdk {
    void* self;
    template<class Signature> Signature slot(unsigned index) const {
        return reinterpret_cast<Signature>((*static_cast<void***>(self))[index]);
    }
};
}

int wmain(int argc, wchar_t** argv) {
    static_assert(sizeof(void*) == 4 && sizeof(UserInfo) == 76);
    if (argc != 5) return 2;
    _setmode(_fileno(stdin), _O_BINARY);
    _setmode(_fileno(stdout), _O_BINARY);
    HMODULE module = LoadLibraryExW(argv[1], nullptr, LOAD_WITH_ALTERED_SEARCH_PATH);
    if (!module) return 3;
    auto entry = reinterpret_cast<void*(*)()>(GetProcAddress(module, "GetAntiBotInterfaceAll"));
    if (!entry) return 4;
    Sdk sdk{entry()};
    if (!sdk.self) return 5;
    int channel = _wtoi(argv[2]);
    unsigned account = wcstoul(argv[3], nullptr, 10), version = wcstoul(argv[4], nullptr, 10);
    Business business(account);
    std::string name = std::to_string(channel);
    if (sdk.slot<int(*)(void*, Business*, char*)>(0)(sdk.self, &business, name.data())) return 6;
    UserInfo info{};
    int key = sdk.slot<int(*)(void*, int, int, unsigned, unsigned, UserInfo*)>(1)(
        sdk.self, channel, 0, account, version, &info);
    if (key <= 0) return 7;
    reply(ready);
    uint8_t op;
    while (std::fread(&op, 1, 1, stdin) == 1) {
        uint32_t length;
        if (std::fread(&length, 4, 1, stdin) != 1) break;
        if (op == check_down) {
            int hit = sdk.slot<int(*)(void*, unsigned, int)>(13)(sdk.self, key, length);
            reply(hit ? listed : plain);
            continue;
        }
        if (length > 95000 || (op != wrap && length > UINT16_MAX)) break;
        std::vector<unsigned char> input(length);
        if (std::fread(input.data(), 1, length, stdin) != length) break;
        if (op == wrap) {
            unsigned size = length + 500;
            std::vector<unsigned char> output(size);
            int result = sdk.slot<int(*)(void*, unsigned, unsigned char*, unsigned, unsigned char*, unsigned*)>(10)(
                sdk.self, key, input.data(), length, output.data(), &size);
            if (result || !size || size > output.size()) reply(rejected);
            else reply(data, output.data(), size);
        } else if (op == unwrap || op == callback) {
            unsigned char output[2800];
            unsigned short size = sizeof(output);
            int result = sdk.slot<int(*)(void*, unsigned, unsigned char*, unsigned short, unsigned char*, unsigned short*)>(11)(
                sdk.self, key, input.data(), static_cast<unsigned short>(length), output, &size);
            if (result || size > sizeof(output)) reply(rejected);
            else if (op == callback || !size) reply(consumed);
            else reply(data, output, size);
        } else if (op == antibot) {
            int result = sdk.slot<int(*)(void*, int, int, unsigned, unsigned char*, unsigned short)>(3)(
                sdk.self, channel, 0, account, input.data(), static_cast<unsigned short>(length));
            reply(result ? rejected : consumed);
        } else break;
    }
    sdk.slot<int(*)(void*, int, int, unsigned)>(2)(sdk.self, channel, 0, account);
    return 0;
}
