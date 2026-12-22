// ChipSharp runtime for the Espressif ESP32: what the camera's bus (esp32_camera.h) makes of the words its DMA wrote: how
// many there are, whether they are a camera's, and the bytes in them. No register is touched here, so the same code runs on
// a PC over made-up words.
//
// The words. In the camera mode of the ESP32's I2S with I2S_RX_FIFO_MOD and I2S_RX_CHAN_MOD 1 (ESP32 TRM v5.9, 22.5.2) a
// 32-bit word of the FIFO is two samples of 16 bits, one a PCLK. The TRM does not say which half comes first; Espressif's
// esp32-camera does (target/esp32/ll_cam.c, commit 823cf9d4: "fifo receives: 00 s1 00 s2, 00 s3 00 s4", s1 in the word's
// bits 16-23 and s2 in its bits 0-7). The camera's eight lines are the low half of a sample, and the eight above them are
// held low by the bus (esp32_camera.h), so a word the DMA wrote always has 0 in bits 8-15 and 24-31.
//
// The end. Nothing in the I2S says how many words the DMA has written to the block it is in, so every word is set to
// CAMERA_EMPTY first, which no sample can be: the words written are those before the first that still is CAMERA_EMPTY. A
// word that is neither (its held lines read 1), or one written after an empty one, is no camera's: the bus does not work as
// it is thought to, and the frame is refused, never guessed at. A frame of an odd number of bytes loses its last: the I2S
// keeps a sample until its word's other half has come. A camera that fills its frames up loses nothing that way; from one
// that does not, a picture whose end is lost so is refused by its driver.
#ifndef ESP32_CAMERA_FRAME_H
#define ESP32_CAMERA_FRAME_H

#include <stdint.h>

// A word the DMA has not written, and the bits that are 0 in every word it has
#define CAMERA_EMPTY 0xffffffffu
#define CAMERA_HELD_LOW 0xff00ff00u

// CameraBusResult (ChipSharp.Hardware)
#define CAMERA_DONE 0
#define CAMERA_NO_FRAME 1
#define CAMERA_NO_DATA 2
#define CAMERA_TOO_BIG 3
#define CAMERA_OVERRUN 4
#define CAMERA_CONTROLLER 5

// How the receiving of a frame ended
#define CAMERA_ENDED_VSYNC 0u     // the frame's end came
#define CAMERA_ENDED_FULL 1u      // the DMA ran out of blocks
#define CAMERA_ENDED_OVERRUN 2u   // the I2S's FIFO was full: samples were lost
#define CAMERA_ENDED_ERROR 3u     // the DMA met a descriptor it could not use
#define CAMERA_ENDED_TIMEOUT 4u   // VSYNC did not change in time

static inline void camera_frame_clear(uint32_t *words, unsigned int count)
{
    for (unsigned int i = 0; i < count; i++)
    {
        words[i] = CAMERA_EMPTY;
    }
}

// The words the DMA wrote, from the first on; -1 when they cannot be a camera's (above).
static inline int camera_frame_words(const uint32_t *words, unsigned int count)
{
    unsigned int written = 0;
    while (written < count && (words[written] & CAMERA_HELD_LOW) == 0)
    {
        written++;
    }

    for (unsigned int i = written; i < count; i++)
    {
        if (words[i] != CAMERA_EMPTY)
        {
            return -1;
        }
    }

    return (int)written;
}

// The first `bytes` bytes of the words, to `to`: two a word, the earlier in its upper half.
static inline void camera_frame_unpack(unsigned char *to, const uint32_t *words, unsigned int bytes)
{
    for (unsigned int i = 0; i + 1u < bytes; i += 2u)
    {
        uint32_t word = *words++;
        to[i] = (unsigned char)(word >> 16);
        to[i + 1u] = (unsigned char)word;
    }

    if ((bytes & 1u) != 0)
    {
        to[bytes - 1u] = (unsigned char)(*words >> 16);
    }
}

// What a frame is, from how its receiving ended and the words it left: a CameraBusResult, the frame's bytes put in `to`
// (`room` at most) and how many came in *length. Too big: more came than `room`, or than the words hold; `to` then has the
// first of them, whole and in order, and *length is what came, or what the words hold. After anything else but
// CAMERA_DONE, `to` is left alone and *length is 0. A frame that lost samples is never done nor too big.
static inline int camera_frame_take(unsigned int ended, const uint32_t *words, unsigned int count, unsigned char *to,
    unsigned int room, int *length)
{
    *length = 0;
    if (ended == CAMERA_ENDED_TIMEOUT)
    {
        return CAMERA_NO_FRAME;
    }

    if (ended == CAMERA_ENDED_OVERRUN)
    {
        return CAMERA_OVERRUN;
    }

    int written = camera_frame_words(words, count);
    if (ended == CAMERA_ENDED_ERROR || written < 0)
    {
        return CAMERA_CONTROLLER;
    }

    if (written == 0)
    {
        return CAMERA_NO_DATA;
    }

    unsigned int came = 2u * (unsigned int)written;
    // every word written: the frame's end and the last word came together, or more came and was lost, which look alike
    int full = ended == CAMERA_ENDED_FULL || (unsigned int)written == count;
    camera_frame_unpack(to, words, came < room ? came : room);
    *length = (int)came;
    return full || came > room ? CAMERA_TOO_BIG : CAMERA_DONE;
}

#endif
