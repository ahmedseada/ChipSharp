// ChipSharp runtime for the nRF52840: the marker of a program that uses ChipSharp.Hardware.ThreadNetwork, which is built
// with OpenThread (Nrf52840Runtime adds this header to such a build alone: src/ChipSharp.Abstractions/ThreadBuild.cs).
// nrf52840_storage.c looks for it (__has_include): OpenThread writes its settings through the same flash controller, from an
// interrupt, so each of Storage's steps then holds that interrupt back.

#ifndef NRF52840_THREAD_H
#define NRF52840_THREAD_H

#define NRF52840_THREAD 1 // the build's marker of OpenThread (only such a build has this header)

#endif
