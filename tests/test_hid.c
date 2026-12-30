/* Host-only assertions for hid_bridge.h. */
#include "hid_bridge.h"
#ifdef NDEBUG
#undef NDEBUG
#endif
#include <assert.h>
#include <stdio.h>

/* Eight buttons followed by signed 8-bit X and Y. No Report ID. */
static const uint8_t mouse8_map[] = {
    0x05, 0x01, 0x09, 0x02, 0xa1, 0x01,
    0x09, 0x01, 0xa1, 0x00,
    0x05, 0x09, 0x19, 0x01, 0x29, 0x08,
    0x15, 0x00, 0x25, 0x01,
    0x75, 0x01, 0x95, 0x08, 0x81, 0x02,
    0x05, 0x01, 0x09, 0x30, 0x09, 0x31,
    0x75, 0x08, 0x95, 0x02, 0x81, 0x06,
    0xc0, 0xc0
};

/* The same 8-bit mouse report map with Report ID 1. */
static const uint8_t mouse8_id_map[] = {
    0x05, 0x01, 0x09, 0x02, 0xa1, 0x01,
    0x85, 0x01,
    0x09, 0x01, 0xa1, 0x00,
    0x05, 0x09, 0x19, 0x01, 0x29, 0x08,
    0x15, 0x00, 0x25, 0x01,
    0x75, 0x01, 0x95, 0x08, 0x81, 0x02,
    0x05, 0x01, 0x09, 0x30, 0x09, 0x31,
    0x75, 0x08, 0x95, 0x02, 0x81, 0x06,
    0xc0, 0xc0
};

/* Eight buttons plus a 12-bit X and a 12-bit Y in a 32-bit report. */
static const uint8_t mouse12_map[] = {
    0x05, 0x01, 0x09, 0x02, 0xa1, 0x01,
    0x09, 0x01, 0xa1, 0x00,
    0x05, 0x09, 0x19, 0x01, 0x29, 0x08,
    0x15, 0x00, 0x25, 0x01,
    0x75, 0x01, 0x95, 0x08, 0x81, 0x02,
    0x05, 0x01, 0x09, 0x30, 0x09, 0x31,
    0x75, 0x0c, 0x95, 0x02, 0x81, 0x06,
    0xc0, 0xc0
};

/* Signed 16-bit X and Y in Report ID 2; one full byte of buttons. */
static const uint8_t mouse16_id_map[] = {
    0x05, 0x01, 0x09, 0x02, 0xa1, 0x01,
    0x85, 0x02,
    0x09, 0x01, 0xa1, 0x00,
    0x05, 0x09, 0x19, 0x01, 0x29, 0x08,
    0x15, 0x00, 0x25, 0x01,
    0x75, 0x01, 0x95, 0x08, 0x81, 0x02,
    0x05, 0x01, 0x09, 0x30, 0x09, 0x31,
    0x75, 0x10, 0x95, 0x02, 0x81, 0x06,
    0xc0, 0xc0
};

/* Eight modifier bits, one reserved byte, then six key-code bytes. */
static const uint8_t keyboard6_map[] = {
    0x05, 0x01, 0x09, 0x06, 0xa1, 0x01,
    0x05, 0x07,
    0x19, 0xe0, 0x29, 0xe7,
    0x15, 0x00, 0x25, 0x01,
    0x75, 0x01, 0x95, 0x08, 0x81, 0x02,
    0x75, 0x08, 0x95, 0x01, 0x81, 0x01,
    0x19, 0x00, 0x29, 0xdf,
    0x75, 0x08, 0x95, 0x06, 0x81, 0x00,
    0xc0
};

/* Vendor application usage with mouse-shaped fields inside it. */
static const uint8_t vendor_map[] = {
    0x06, 0x00, 0xff, 0x09, 0x01, 0xa1, 0x01,
    0x05, 0x01, 0x09, 0x30, 0x09, 0x31,
    0x75, 0x08, 0x95, 0x02, 0x81, 0x06,
    0xc0
};

/* Composite HID regression descriptor.
 * Report ID 1 is a mouse with five buttons, 12-bit relative X/Y and an
 * 8-bit wheel. Report ID 2 is a six-key keyboard and ID 3 is consumer. */
static const uint8_t demo_monitor_map[] = {
    0x00, 0x05, 0x01, 0x09, 0x02, 0xa1, 0x01, 0x09, 0x01, 0xa1, 0x00, 0x85, 0x01, 0x05, 0x09, 0x19,
    0x01, 0x29, 0x05, 0x15, 0x00, 0x25, 0x01, 0x95, 0x05, 0x75, 0x01, 0x81, 0x02, 0x95, 0x01, 0x75,
    0x03, 0x81, 0x01, 0x05, 0x01, 0x09, 0x30, 0x09, 0x31, 0x16, 0x01, 0xf8, 0x26, 0xff, 0x07, 0x75,
    0x0c, 0x95, 0x02, 0x81, 0x06, 0x05, 0x01, 0x09, 0x38, 0x15, 0x81, 0x25, 0x7f, 0x75, 0x08, 0x95,
    0x01, 0x81, 0x06, 0xc0, 0xc0, 0x00, 0x05, 0x01, 0x09, 0x06, 0xa1, 0x01, 0x85, 0x02, 0x05, 0x07,
    0x19, 0xe0, 0x29, 0xe7, 0x15, 0x00, 0x25, 0x01, 0x75, 0x01, 0x95, 0x08, 0x81, 0x02, 0x95, 0x05,
    0x05, 0x08, 0x19, 0x01, 0x29, 0x05, 0x91, 0x02, 0x95, 0x01, 0x75, 0x03, 0x91, 0x01, 0x95, 0x06,
    0x75, 0x08, 0x15, 0x00, 0x26, 0xa4, 0x00, 0x05, 0x07, 0x19, 0x00, 0x2a, 0xa4, 0x00, 0x81, 0x00,
    0xc0, 0x00, 0x05, 0x0c, 0x09, 0x01, 0xa1, 0x01, 0x85, 0x03, 0x19, 0x00, 0x2a, 0x3c, 0x03, 0x15,
    0x00, 0x26, 0x3c, 0x03, 0x95, 0x01, 0x75, 0x10, 0x81, 0x00, 0xc0
};

static void pack_mouse12(uint8_t report[4], uint8_t buttons, int16_t x, int16_t y)
{
    uint32_t packed = (uint32_t)buttons;
    packed |= ((uint32_t)x & 0x0fffu) << 8;
    packed |= ((uint32_t)y & 0x0fffu) << 20;
    for (unsigned i = 0; i < 4; i++) {
        report[i] = (uint8_t)(packed >> (8u * i));
    }
}

static void test_mouse_8bit(void)
{
    layout_t mouse;
    held_t held = {0};
    motion_t motion = {0};

    assert(parse_map(&mouse, MOUSE, 0, mouse8_map, (uint16_t)sizeof(mouse8_map)));
    assert(mouse.role == MOUSE);
    assert(mouse.id == 0);
    assert(mouse.bits == 24);

    const uint8_t report[] = {0xa5, 0x80, 0xff};
    assert(decode_report(&mouse, report, sizeof(report), &held, &motion));
    assert(held.buttons == 0xa5);
    assert(held.mods == 0 && held.keys[0] == 0);
    assert(motion.x == -128);
    assert(motion.y == -1);

    const uint8_t positive[] = {0x00, 0x7f, 0x01};
    assert(decode_report(&mouse, positive, sizeof(positive), &held, &motion));
    assert(held.buttons == 0);
    assert(motion.x == 127);
    assert(motion.y == 1);

    /* The unnumbered layout accepts only the exact payload length. */
    assert(!decode_report(&mouse, report, 0, &held, &motion));
    assert(!decode_report(&mouse, report, 2, &held, &motion));
    assert(!decode_report(&mouse, report, 4, &held, &motion));
    assert(!decode_report(&mouse, NULL, sizeof(report), &held, &motion));
    const uint8_t with_extra_id[] = {0x01, 0xa5, 0x80, 0xff};
    assert(!decode_report(&mouse, with_extra_id, sizeof(with_extra_id), &held, &motion));

    assert(parse_map(&mouse, MOUSE, 1, mouse8_id_map, (uint16_t)sizeof(mouse8_id_map)));
    assert(mouse.id == 1 && mouse.bits == 24);
    const uint8_t payload[] = {0x5a, 0xff, 0x80};
    assert(decode_report(&mouse, payload, sizeof(payload), &held, &motion));
    assert(held.buttons == 0x5a && motion.x == -1 && motion.y == -128);

    /* A numbered report accepts the ID-prefixed or the bare payload form. */
    const uint8_t framed[] = {0x01, 0x5a, 0xff, 0x80};
    assert(decode_report(&mouse, framed, sizeof(framed), &held, &motion));
    assert(held.buttons == 0x5a && motion.x == -1 && motion.y == -128);

    const uint8_t wrong_id[] = {0x02, 0x5a, 0xff, 0x80};
    assert(!decode_report(&mouse, wrong_id, sizeof(wrong_id), &held, &motion));
    assert(!decode_report(&mouse, framed, 2, &held, &motion));
    assert(!decode_report(&mouse, framed, 0, &held, &motion));
}

static void test_mouse_12bit_negative(void)
{
    static const struct {
        int16_t x, y;
        uint8_t buttons;
    } cases[] = {
        {-2048, -2048, 0xa5},
        {-2047, -1, 0x01},
        {-1365, -683, 0x80},
        {-1, -1, 0xff},
        {2047, 0, 0x00},
        {0, 2047, 0x18}
    };
    layout_t mouse;
    held_t held = {0};
    motion_t motion = {0};

    assert(parse_map(&mouse, MOUSE, 0, mouse12_map, (uint16_t)sizeof(mouse12_map)));
    assert(mouse.role == MOUSE && mouse.id == 0 && mouse.bits == 32);
    assert(mouse.f[8].offset == 8 && mouse.f[8].width == 12 && mouse.f[8].usage == 48);
    assert(mouse.f[9].offset == 20 && mouse.f[9].width == 12 && mouse.f[9].usage == 49);

    for (unsigned i = 0; i < sizeof(cases) / sizeof(cases[0]); i++) {
        uint8_t report[4];
        pack_mouse12(report, cases[i].buttons, cases[i].x, cases[i].y);
        assert(decode_report(&mouse, report, sizeof(report), &held, &motion));
        assert(held.buttons == cases[i].buttons);
        assert(motion.x == cases[i].x);
        assert(motion.y == cases[i].y);
        assert(motion.wheel == 0);
    }

    uint8_t truncated[4];
    pack_mouse12(truncated, 0, -1, -1);
    assert(!decode_report(&mouse, truncated, 3, &held, &motion));
}

static void test_mouse_16bit_and_report_ids(void)
{
    layout_t mouse;
    held_t held = {0};
    motion_t motion = {0};

    assert(parse_map(&mouse, MOUSE, 2, mouse16_id_map, (uint16_t)sizeof(mouse16_id_map)));
    assert(mouse.role == MOUSE && mouse.id == 2 && mouse.bits == 40);
    assert(mouse.f[8].offset == 8 && mouse.f[8].width == 16);
    assert(mouse.f[9].offset == 24 && mouse.f[9].width == 16);

    const uint8_t extremes[] = {0x02, 0x81, 0x00, 0x80, 0xff, 0x7f};
    assert(decode_report(&mouse, extremes, sizeof(extremes), &held, &motion));
    assert(held.buttons == 0x81);
    assert(motion.x == -32768);
    assert(motion.y == 32767);

    const uint8_t negatives[] = {0x02, 0x7e, 0xff, 0xff, 0x00, 0x80};
    assert(decode_report(&mouse, negatives, sizeof(negatives), &held, &motion));
    assert(held.buttons == 0x7e);
    assert(motion.x == -1);
    assert(motion.y == -32768);

    /* The same report with its Report ID supplied out of band. */
    assert(decode_report(&mouse, extremes + 1, sizeof(extremes) - 1, &held, &motion));
    assert(motion.x == -32768 && motion.y == 32767);

    uint8_t wrong_id[sizeof(extremes)];
    memcpy(wrong_id, extremes, sizeof(wrong_id));
    wrong_id[0] = 1;
    assert(!decode_report(&mouse, wrong_id, sizeof(wrong_id), &held, &motion));
    assert(!decode_report(&mouse, extremes, 4, &held, &motion));
    assert(!decode_report(&mouse, extremes, 0, &held, &motion));
    assert(!decode_report(&mouse, NULL, sizeof(extremes), &held, &motion));
}

static void test_truncation_and_roles(void)
{
    layout_t layout;
    held_t held = {0};
    motion_t motion = {0};
    const uint8_t sample[] = {0x01, 0x02, 0x03};

    /* No proper prefix of any valid map is a complete report map. */
    for (size_t n = 0; n < sizeof(mouse8_map); n++) {
        assert(!parse_map(&layout, MOUSE, 0, mouse8_map, (uint16_t)n));
    }
    for (size_t n = 0; n < sizeof(mouse12_map); n++) {
        assert(!parse_map(&layout, MOUSE, 0, mouse12_map, (uint16_t)n));
    }
    for (size_t n = 0; n < sizeof(mouse16_id_map); n++) {
        assert(!parse_map(&layout, MOUSE, 2, mouse16_id_map, (uint16_t)n));
    }
    for (size_t n = 0; n < sizeof(keyboard6_map); n++) {
        assert(!parse_map(&layout, KEYBOARD, 0, keyboard6_map, (uint16_t)n));
    }
    assert(!parse_map(&layout, MOUSE, 0, NULL, (uint16_t)sizeof(mouse8_map)));
    assert(!parse_map(&layout, MOUSE, 0, mouse8_map, 0));

    /* Only an explicitly provisioned role is accepted. */
    assert(!parse_map(&layout, 0, 0, mouse8_map, (uint16_t)sizeof(mouse8_map)));
    assert(!parse_map(&layout, 3, 0, mouse8_map, (uint16_t)sizeof(mouse8_map)));
    assert(!parse_map(&layout, 0xff, 0, mouse8_map, (uint16_t)sizeof(mouse8_map)));
    assert(!parse_map(&layout, KEYBOARD, 0, mouse8_map, (uint16_t)sizeof(mouse8_map)));
    assert(!parse_map(&layout, MOUSE, 0, keyboard6_map, (uint16_t)sizeof(keyboard6_map)));
    assert(!parse_map(&layout, MOUSE, 0, vendor_map, (uint16_t)sizeof(vendor_map)));
    assert(!parse_map(&layout, KEYBOARD, 0, vendor_map, (uint16_t)sizeof(vendor_map)));

    /* An unparsed or unsupported-role layout never decodes a report. */
    memset(&layout, 0, sizeof(layout));
    assert(!decode_report(&layout, sample, sizeof(sample), &held, &motion));
    layout.role = 3;
    assert(!decode_report(&layout, sample, sizeof(sample), &held, &motion));

    /* An SSAP report map may start with one zero type byte. */
    uint8_t prefixed[1 + sizeof(mouse12_map)];
    prefixed[0] = 0;
    memcpy(prefixed + 1, mouse12_map, sizeof(mouse12_map));
    assert(parse_map(&layout, MOUSE, 0, prefixed, (uint16_t)sizeof(prefixed)));
    assert(layout.role == MOUSE && layout.bits == 32);
}

static void test_demo_monitor_map_regression(void)
{
    /* ID 1 wire frames: ID, five buttons, packed 12-bit X/Y, wheel. */
    static const struct {
        uint8_t framed[6];
        uint8_t buttons;
        int16_t x;
        int16_t y;
        int8_t wheel;
    } mouse_cases[] = {
        {{0x01, 0x15, 0xff, 0x17, 0x80, 0xff}, 0x15, 2047, -2047, -1},
        {{0x01, 0x0a, 0x01, 0xf8, 0x7f, 0x7f}, 0x0a, -2047, 2047, 127},
        {{0x01, 0x1f, 0xff, 0xff, 0xff, 0x81}, 0x1f, -1, -1, -127}
    };
    static const uint8_t keyboard_framed[] = {
        0x02, 0xa5, 0x04, 0x05, 0x06, 0x1c, 0x1d, 0x1e
    };
    static const uint8_t expected_keys[6] = {
        0x04, 0x05, 0x06, 0x1c, 0x1d, 0x1e
    };
    const uint16_t map_len = (uint16_t)sizeof(demo_monitor_map);
    layout_t mouse = {0}, keyboard = {0}, rejected = {0};
    held_t held = {0};
    motion_t motion = {0};

    assert(sizeof(demo_monitor_map) == 155);

    assert(parse_map(&mouse, MOUSE, 1, demo_monitor_map, map_len));
    assert(mouse.role == MOUSE && mouse.id == 1 && mouse.bits == 40);
    assert(mouse.count == 8);
    for (unsigned i = 0; i < 5; i++) {
        assert((unsigned)mouse.f[i].offset == i);
        assert(mouse.f[i].width == 1 && mouse.f[i].count == 1);
        assert((unsigned)mouse.f[i].usage == i + 1u && mouse.f[i].page == 9);
    }
    assert(mouse.f[5].offset == 8 && mouse.f[5].width == 12);
    assert(mouse.f[5].count == 1 && mouse.f[5].usage == 48 && mouse.f[5].page == 1);
    assert(mouse.f[6].offset == 20 && mouse.f[6].width == 12);
    assert(mouse.f[6].count == 1 && mouse.f[6].usage == 49 && mouse.f[6].page == 1);
    assert(mouse.f[7].offset == 32 && mouse.f[7].width == 8);
    assert(mouse.f[7].count == 1 && mouse.f[7].usage == 56 && mouse.f[7].page == 1);

    for (unsigned i = 0; i < sizeof(mouse_cases) / sizeof(mouse_cases[0]); i++) {
        /* Accept the ID-prefixed wire report or the bare SSAP payload. */
        for (unsigned form = 0; form < 2; form++) {
            const uint8_t *report = mouse_cases[i].framed + form;
            unsigned report_len = (unsigned)(sizeof(mouse_cases[i].framed) - form);
            assert(decode_report(&mouse, report, report_len, &held, &motion));
            assert(held.buttons == mouse_cases[i].buttons);
            assert(held.mods == 0);
            for (unsigned j = 0; j < 6; j++) {
                assert(held.keys[j] == 0);
            }
            assert(motion.x == mouse_cases[i].x);
            assert(motion.y == mouse_cases[i].y);
            assert(motion.wheel == mouse_cases[i].wheel);
        }
    }

    assert(parse_map(&keyboard, KEYBOARD, 2, demo_monitor_map, map_len));
    assert(keyboard.role == KEYBOARD && keyboard.id == 2 && keyboard.bits == 56);
    assert(keyboard.count == 2);
    assert(keyboard.f[0].offset == 0 && keyboard.f[0].width == 1);
    assert(keyboard.f[0].count == 8 && keyboard.f[0].usage == 224 && keyboard.f[0].page == 7);
    assert(keyboard.f[1].offset == 8 && keyboard.f[1].width == 8);
    assert(keyboard.f[1].count == 6 && keyboard.f[1].usage == 0 && keyboard.f[1].page == 7);

    /* The ID 2 report starts at its own bit cursor, not after ID 1. */
    for (unsigned form = 0; form < 2; form++) {
        const uint8_t *report = keyboard_framed + form;
        unsigned report_len = (unsigned)(sizeof(keyboard_framed) - form);
        assert(decode_report(&keyboard, report, report_len, &held, &motion));
        assert(held.mods == 0xa5 && held.buttons == 0);
        for (unsigned i = 0; i < 6; i++) {
            assert(held.keys[i] == expected_keys[i]);
        }
        assert(motion.x == 0 && motion.y == 0 && motion.wheel == 0);
    }

    /* ID 1 must not consume an ID 2 keyboard frame, and vice versa. */
    assert(!decode_report(&mouse, keyboard_framed, sizeof(keyboard_framed), &held, &motion));
    assert(!decode_report(&keyboard, mouse_cases[0].framed, sizeof(mouse_cases[0].framed), &held, &motion));

    uint8_t wrong_mouse_id[6];
    memcpy(wrong_mouse_id, mouse_cases[0].framed, sizeof(wrong_mouse_id));
    wrong_mouse_id[0] = 2;
    assert(!decode_report(&mouse, wrong_mouse_id, sizeof(wrong_mouse_id), &held, &motion));

    uint8_t wrong_keyboard_id[sizeof(keyboard_framed)];
    memcpy(wrong_keyboard_id, keyboard_framed, sizeof(wrong_keyboard_id));
    wrong_keyboard_id[0] = 1;
    assert(!decode_report(&keyboard, wrong_keyboard_id, sizeof(wrong_keyboard_id), &held, &motion));

    assert(!decode_report(&mouse, mouse_cases[0].framed + 1, 4, &held, &motion));
    assert(!decode_report(&keyboard, keyboard_framed + 1, 6, &held, &motion));

    assert(!parse_map(&rejected, MOUSE, 2, demo_monitor_map, map_len));
    assert(!parse_map(&rejected, KEYBOARD, 1, demo_monitor_map, map_len));
    assert(!parse_map(&rejected, MOUSE, 3, demo_monitor_map, map_len));
    assert(!parse_map(&rejected, KEYBOARD, 3, demo_monitor_map, map_len));
    assert(!parse_map(&rejected, MOUSE, 1, demo_monitor_map, (uint16_t)(map_len - 1)));
}

static void test_keyboard_6key(void)
{
    layout_t keyboard;
    held_t held = {0};
    motion_t motion = {0};

    assert(parse_map(&keyboard, KEYBOARD, 0, keyboard6_map, (uint16_t)sizeof(keyboard6_map)));
    assert(keyboard.role == KEYBOARD && keyboard.id == 0 && keyboard.bits == 64);

    /* Nonzero reserved byte must be ignored; all six key slots are decoded. */
    const uint8_t report[] = {
        0xa5, 0xff, 0x04, 0x05, 0x06, 0x1c, 0x1d, 0x1e
    };
    assert(decode_report(&keyboard, report, sizeof(report), &held, &motion));
    assert(held.mods == 0xa5);
    assert(held.buttons == 0);
    const uint8_t expected[6] = {0x04, 0x05, 0x06, 0x1c, 0x1d, 0x1e};
    for (unsigned i = 0; i < 6; i++) {
        assert(held.keys[i] == expected[i]);
    }
    assert(motion.x == 0 && motion.y == 0 && motion.wheel == 0);

    assert(!decode_report(&keyboard, report, 7, &held, &motion));
    assert(!decode_report(&keyboard, report, 9, &held, &motion));
    assert(!decode_report(&keyboard, NULL, sizeof(report), &held, &motion));
    assert(!decode_report(&keyboard, report, 0, &held, &motion));
}

static void test_merge_held_disconnect(void)
{
    layout_t keyboard;
    held_t states[SLOTS] = {0};
    held_t both, after_a, after_b, none;
    motion_t motion = {0};

    assert(parse_map(&keyboard, KEYBOARD, 0, keyboard6_map, (uint16_t)sizeof(keyboard6_map)));

    /* Both keyboards share key 0x04; the remaining keys are distinct. */
    const uint8_t report_a[] = {0x02, 0x00, 0x04, 0x05, 0x06, 0x00, 0x00, 0x00};
    const uint8_t report_b[] = {0x01, 0x00, 0x04, 0x07, 0x08, 0x00, 0x00, 0x00};
    assert(decode_report(&keyboard, report_a, sizeof(report_a), &states[0], &motion));
    assert(decode_report(&keyboard, report_b, sizeof(report_b), &states[1], &motion));

    both = merge_held(states);
    assert(both.mods == 0x03);
    assert(both.buttons == 0);
    const uint8_t both_keys[6] = {0x04, 0x05, 0x06, 0x07, 0x08, 0x00};
    for (unsigned i = 0; i < 6; i++) {
        assert(both.keys[i] == both_keys[i]);
    }
    unsigned shared = 0;
    for (unsigned i = 0; i < 6; i++) {
        shared += both.keys[i] == 0x04;
    }
    assert(shared == 1);

    /* Disconnect A. The shared key remains held by B, with no stale A keys. */
    states[0] = (held_t){0};
    after_a = merge_held(states);
    assert(after_a.mods == 0x01);
    const uint8_t b_keys[6] = {0x04, 0x07, 0x08, 0x00, 0x00, 0x00};
    for (unsigned i = 0; i < 6; i++) {
        assert(after_a.keys[i] == b_keys[i]);
    }

    /* Disconnect B instead. The shared key remains held by A. */
    states[0] = (held_t){.mods = 0x02, .keys = {0x04, 0x05, 0x06}};
    states[1] = (held_t){0};
    after_b = merge_held(states);
    assert(after_b.mods == 0x02);
    const uint8_t a_keys[6] = {0x04, 0x05, 0x06, 0x00, 0x00, 0x00};
    for (unsigned i = 0; i < 6; i++) {
        assert(after_b.keys[i] == a_keys[i]);
    }

    states[0] = (held_t){0};
    none = merge_held(states);
    assert(none.buttons == 0 && none.mods == 0);
    for (unsigned i = 0; i < 6; i++) {
        assert(none.keys[i] == 0);
    }
}

int main(void)
{
    test_mouse_8bit();
    test_mouse_12bit_negative();
    test_mouse_16bit_and_report_ids();
    test_truncation_and_roles();
    test_demo_monitor_map_regression();
    test_keyboard_6key();
    test_merge_held_disconnect();
    puts("test_hid: all assertions passed");
    return 0;
}
