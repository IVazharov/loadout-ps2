// Tests of sha256.c built for the PC: `make -C ps2 test`. The digests are FIPS 180-2's examples.

#include "sha256.h"

#include <stdio.h>
#include <string.h>

static int failures;

static void expect(const char *name, const unsigned char digest[SHA256_BYTES], const char *hex)
{
    char text[2 * SHA256_BYTES + 1];
    for (int i = 0; i < SHA256_BYTES; i++)
        snprintf(text + 2 * i, 3, "%02x", digest[i]);
    if (strcmp(text, hex) != 0)
    {
        printf("FAIL %s: %s, expected %s\n", name, text, hex);
        failures++;
    }
}

// The digest of text added in pieces of `piece` bytes.
static void expect_text(const char *name, const char *text, size_t piece, const char *hex)
{
    struct sha256 sum;
    unsigned char digest[SHA256_BYTES];
    size_t length = strlen(text);
    sha256_start(&sum);
    for (size_t at = 0; at < length; at += piece)
        sha256_add(&sum, text + at, length - at < piece ? length - at : piece);
    sha256_end(&sum, digest);
    expect(name, digest, hex);
}

int main(void)
{
    static const char *const two_blocks = "abcdbcdecdefdefgefghfghighijhijkijkljklmklmnlmnomnopnopq";
    static char a[1000];
    struct sha256 sum;
    unsigned char digest[SHA256_BYTES];

    expect_text("empty", "", 1, "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855");
    expect_text("abc", "abc", 1, "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad");
    for (size_t piece = 1; piece <= 64; piece++)
        expect_text("two blocks", two_blocks, piece, "248d6a61d20638b8e5c026930c3e6039a33ce45964ff2167f6ecedd419db06c1");

    // A million a's, a thousand at a time: many blocks, as HDD-OSD's file has.
    memset(a, 'a', sizeof(a));
    sha256_start(&sum);
    for (int i = 0; i < 1000; i++)
        sha256_add(&sum, a, sizeof(a));
    sha256_end(&sum, digest);
    expect("a million a's", digest, "cdc76e5c9914fb9281a1c7e284d73e67f1809a48a497200e046d39ccc7112cd0");

    if (failures)
    {
        printf("sha256: %d failure(s)\n", failures);
        return 1;
    }
    printf("sha256: all passed\n");
    return 0;
}
