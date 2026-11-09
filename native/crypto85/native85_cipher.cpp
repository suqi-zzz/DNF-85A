#include <algorithm>
#include <array>
#include <cstring>
#include <memory>
#include <vector>
#include "infra/security/crypto/crypto_shift.h"
#include "infra/security/crypto/crypto_rijndael.h"
#include "infra/security/crypto/crypto_blowfish.h"
#include "infra/security/crypto/crypto_rc6.h"
#include "infra/security/crypto/crypto_twofish.h"
#include "infra/security/crypto/crypto_tea.h"
#include "infra/security/crypto/crypto_kasumi.h"
#include "infra/security/crypto/crypto_xtea.h"
#include "infra/security/crypto/crypto_noekeon.h"
#include "infra/security/crypto/crypto_khazad.h"
#include "infra/security/crypto/crypto_cast5.h"
#include "infra/security/crypto/crypto_skipjack.h"
#include "infra/security/crypto/crypto_multi2.h"
#include "infra/security/crypto/crypto_anubis.h"
#include "infra/security/policy/pi_sender_manager.h"

namespace {
struct Context {
    std::array<std::unique_ptr<ICryptoGraph>,14> graphs;
    PISenderManager sender;
    Context() : graphs{{
        std::unique_ptr<ICryptoGraph>(new CNCryptoShift()),
        std::unique_ptr<ICryptoGraph>(new CNCryptoRijndael()),
        std::unique_ptr<ICryptoGraph>(new CNCryptoBlowFish()),
        std::unique_ptr<ICryptoGraph>(new CNCryptoRc6()),
        std::unique_ptr<ICryptoGraph>(new CNCryptoTwoFish()),
        std::unique_ptr<ICryptoGraph>(new CNCryptoTea()),
        std::unique_ptr<ICryptoGraph>(new CNCryptoKasumi()),
        std::unique_ptr<ICryptoGraph>(new CNCryptoXTea()),
        std::unique_ptr<ICryptoGraph>(new CNCryptoNoekeon()),
        std::unique_ptr<ICryptoGraph>(new CNCryptoKhazad()),
        std::unique_ptr<ICryptoGraph>(new CNCryptoCast5()),
        std::unique_ptr<ICryptoGraph>(new CNCryptoSkipjack()),
        std::unique_ptr<ICryptoGraph>(new CNCryptoMulti2()),
        std::unique_ptr<ICryptoGraph>(new CNCryptoAnubis())}} {}
    int key_length() const {
        int n=0;
        for(const auto& g:graphs)n+=g->GetKeySize();
        return n;
    }
};
}

#define API extern "C" __declspec(dllexport)

API int native85_key_length() {
    try {return Context().key_length();}catch(...){return -1;}
}
API void* native85_create(const unsigned char* key,int length) {
    try {
        std::unique_ptr<Context> c(new Context());
        if(!key || length!=c->key_length())return nullptr;
        int at=0;
        for(auto& g:c->graphs) {
            const int n=g->GetKeySize();
            if(g->Initialize(key+at,n)!=CRYPTO_RESULT_OK)return nullptr;
            at+=n;
        }
        return c.release();
    }catch(...){return nullptr;}
}
API void native85_destroy(void* context) {delete static_cast<Context*>(context);}
API int native85_transform(void* context,int packet_id,int decrypt,
    const unsigned char* input,int length,unsigned char* output,int capacity) {
    try {
        if(!context || packet_id<0 || length<0 || capacity<0)return -1;
        if(length==0)return 0;
        if(!input || !output)return -1;
        ICryptoGraph* g=static_cast<Context*>(context)->graphs[packet_id%14].get();
        const int block=g->GetBlockSize();
        if(block<=0)return -2;
        const int n=((length+block-1)/block)*block;
        if(n>capacity || (decrypt&&n!=length))return -3;
        std::vector<unsigned char> padded(n,0);
        std::memcpy(padded.data(),input,length);
        const int result=decrypt?g->Decrypt(padded.data(),n,output,capacity)
            :g->Encrypt(padded.data(),n,output,capacity);
        return result==CRYPTO_RESULT_OK?n:-static_cast<int>(result&0xffff);
    }catch(...){return -4;}
}
API unsigned int native85_send_hash(void* context,unsigned char* payload,
    unsigned int length,int reset) {
    return static_cast<Context*>(context)->sender.MakeHashForSending(payload,length,reset!=0);
}
