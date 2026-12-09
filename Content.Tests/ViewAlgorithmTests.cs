using System;
using System.Collections.Generic;
using NUnit.Framework;
using OpenDreamShared.Dream;

namespace Content.Tests;

/// <summary>
/// <see cref="ViewAlgorithm"/>'s darkness (luminosity and see_in_dark), checked against BYOND 516.
/// Each case is a view() from a mob in dd.exe, with the same walls and lights; the expected maps are what it returned.
/// </summary>
[TestFixture]
public sealed class ViewAlgorithmTests {
    // Each row is "map | expected", north at the top.
    // Map: . dark floor, W wall, 1-9 floor with a light of that luminosity, @ the eye,
    //      L floor in a lit area, M wall in a lit area, a-i wall with a light of luminosity 1-9
    // Expected: V visible, - not
    private static IEnumerable<TestCaseData> ByondCases() => [
        Case("s1_0", seeInDark: 0, eyeLuminosity: 0,
            "............... | ---------------",
            "............... | ---------------",
            "............... | ---------------",
            "............... | ---------------",
            "............... | ---------------",
            "............... | ---------------",
            "............... | ---------------",
            ".......@....... | ---------------",
            "............... | ---------------",
            "............... | ---------------",
            "............... | ---------------",
            "............... | ---------------",
            "............... | ---------------",
            "............... | ---------------",
            "............... | ---------------"),
        Case("s1_2", seeInDark: 2, eyeLuminosity: 0,
            "............... | ---------------",
            "............... | ---------------",
            "............... | ---------------",
            "............... | ---------------",
            "............... | ---------------",
            "............... | ---------------",
            "............... | ------VVV------",
            ".......@....... | ------VVV------",
            "............... | ------VVV------",
            "............... | ---------------",
            "............... | ---------------",
            "............... | ---------------",
            "............... | ---------------",
            "............... | ---------------",
            "............... | ---------------"),
        Case("s1_7", seeInDark: 7, eyeLuminosity: 0,
            "............... | ---------------",
            "............... | -VVVVVVVVVVVVV-",
            "............... | -VVVVVVVVVVVVV-",
            "............... | -VVVVVVVVVVVVV-",
            "............... | -VVVVVVVVVVVVV-",
            "............... | -VVVVVVVVVVVVV-",
            "............... | -VVVVVVVVVVVVV-",
            ".......@....... | -VVVVVVVVVVVVV-",
            "............... | -VVVVVVVVVVVVV-",
            "............... | -VVVVVVVVVVVVV-",
            "............... | -VVVVVVVVVVVVV-",
            "............... | -VVVVVVVVVVVVV-",
            "............... | -VVVVVVVVVVVVV-",
            "............... | -VVVVVVVVVVVVV-",
            "............... | ---------------"),
        Case("s1_8", seeInDark: 8, eyeLuminosity: 0,
            "............... | VVVVVVVVVVVVVVV",
            "............... | VVVVVVVVVVVVVVV",
            "............... | VVVVVVVVVVVVVVV",
            "............... | VVVVVVVVVVVVVVV",
            "............... | VVVVVVVVVVVVVVV",
            "............... | VVVVVVVVVVVVVVV",
            "............... | VVVVVVVVVVVVVVV",
            ".......@....... | VVVVVVVVVVVVVVV",
            "............... | VVVVVVVVVVVVVVV",
            "............... | VVVVVVVVVVVVVVV",
            "............... | VVVVVVVVVVVVVVV",
            "............... | VVVVVVVVVVVVVVV",
            "............... | VVVVVVVVVVVVVVV",
            "............... | VVVVVVVVVVVVVVV",
            "............... | VVVVVVVVVVVVVVV"),
        Case("s2_3", seeInDark: 3, eyeLuminosity: 0,
            "........W.. | -----------",
            "........W.. | -----------",
            "........W.. | -----------",
            "..WWW...W.. | ---VVVVV---",
            "........W.. | ---VVVVV---",
            ".....@..W.. | ---VVVVV---",
            "........W.. | ---VVVVV---",
            "WW......W.. | ---VVVVV---",
            "........W.. | -----------",
            "...W....W.. | -----------",
            "........W.. | -----------"),
        Case("s2_4", seeInDark: 4, eyeLuminosity: 0,
            "........W.. | -----------",
            "........W.. | -----------",
            "........W.. | ----VVVVV--",
            "..WWW...W.. | --VVVVVVV--",
            "........W.. | --VVVVVVV--",
            ".....@..W.. | --VVVVVVV--",
            "........W.. | --VVVVVVV--",
            "WW......W.. | --VVVVVVV--",
            "........W.. | --VVVVVVV--",
            "...W....W.. | -----------",
            "........W.. | -----------"),
        Case("s3_off3", seeInDark: 0, eyeLuminosity: 0,
            "........... | -----------",
            "........... | ------VVVVV",
            "........... | ------VVVVV",
            "........3.. | ------VVVVV",
            "........... | ------VVVVV",
            ".....@..... | ------VVVVV",
            "........... | -----------",
            "........... | -----------",
            "........... | -----------",
            "........... | -----------",
            "........... | -----------"),
        Case("s5a", seeInDark: 0, eyeLuminosity: 0,
            "......W.... | -----------",
            "......W.... | -----------",
            "......W.... | -----------",
            "......W.... | -----------",
            "......W.... | -----------",
            ".....@W3... | -----------",
            "......W.... | -----------",
            "......W.... | -----------",
            "......W.... | -----------",
            "......W.... | -----------",
            "......W.... | -----------"),
        Case("s5b", seeInDark: 0, eyeLuminosity: 0,
            "........... | -----------",
            "........... | -----------",
            "........... | -----------",
            "......W.... | -----------",
            "......W.... | -----------",
            ".....@W3... | -----------",
            "......W.... | -----------",
            "......W.... | -----------",
            "......W.... | -----------",
            "......W.... | -----------",
            "......W.... | -----------"),
        Case("s5d", seeInDark: 0, eyeLuminosity: 2,
            "........... | -----------",
            "........... | -----------",
            "........... | -----------",
            "........... | -----------",
            "WWWWWWWWWWW | ----VVV----",
            ".....@..... | ----VVV----",
            "........... | ----VVV----",
            "........... | -----------",
            "........... | -----------",
            "........... | -----------",
            "........... | -----------"),
        Case("s5e", seeInDark: 0, eyeLuminosity: 1,
            "........... | -----------",
            "........... | -----------",
            "........... | -----------",
            "........... | -----------",
            "WWWWWWWWWWW | -----------",
            ".....@..... | -----V-----",
            "........... | -----------",
            "........... | -----------",
            "........... | -----------",
            "........... | -----------",
            "........... | -----------"),
        Case("s5f", seeInDark: 2, eyeLuminosity: 0,
            "........... | -----------",
            "........... | -----------",
            "........... | -----------",
            "WWWWWWWWWWW | -----------",
            "........... | ----VVV----",
            ".....@..... | ----VVV----",
            "........... | ----VVV----",
            "........... | -----------",
            "........... | -----------",
            "........... | -----------",
            "........... | -----------"),
        Case("s5g", seeInDark: 3, eyeLuminosity: 0,
            "........... | -----------",
            "........... | -----------",
            "........... | -----------",
            "WWWWWWWWWWW | ---VVVVV---",
            "........... | ---VVVVV---",
            ".....@..... | ---VVVVV---",
            "........... | ---VVVVV---",
            "........... | ---VVVVV---",
            "........... | -----------",
            "........... | -----------",
            "........... | -----------"),
        Case("s5h", seeInDark: 0, eyeLuminosity: 0,
            "........... | -----------",
            "........... | -----------",
            "........... | -----------",
            "........... | -----------",
            ".......WWW. | -----------",
            ".....@.W3W. | -----------",
            ".......WWW. | -----------",
            "........... | -----------",
            "........... | -----------",
            "........... | -----------",
            "........... | -----------"),
        Case("s5i", seeInDark: 0, eyeLuminosity: 3,
            "........... | -----------",
            "........... | -----------",
            "........... | -----------",
            "........... | ---VV------",
            ".....W..... | ---VVV-----",
            ".....@W.... | ---VVVV----",
            "........... | ---VVVVV---",
            "........... | ---VVVVV---",
            "........... | -----------",
            "........... | -----------",
            "........... | -----------"),
        Case("s5j", seeInDark: 0, eyeLuminosity: 4,
            "........... | -----------",
            "........... | -----------",
            "........... | -----------",
            "........... | -----------",
            "WWWWWWWWWWW | --VVVVVV---",
            ".....@.W... | --VVVVVV---",
            ".......W... | --VVVVVV---",
            ".......W... | --VVVVVV---",
            ".......W... | --VVVVVV---",
            ".......W... | -----------",
            ".......W... | -----------"),
        Case("s5l", seeInDark: 3, eyeLuminosity: 0,
            "........... | -----------",
            "........... | -----------",
            "........... | -----------",
            "........... | -----------",
            "....WWW.... | ----VVV----",
            "....W@W.... | ----VVV----",
            "....WWW.... | ----VVV----",
            "........... | -----------",
            "........... | -----------",
            "........... | -----------",
            "........... | -----------"),
        Case("s6b", seeInDark: 1, eyeLuminosity: 0,
            ".........LL | ---------VV",
            ".........LL | ---------VV",
            ".........LL | ---------VV",
            ".........LL | ---------VV",
            ".........LL | ---------VV",
            ".....@...LL | -----V---VV",
            ".........LL | ---------VV",
            ".........LL | ---------VV",
            ".........LL | ---------VV",
            ".........LL | ---------VV",
            ".........LL | ---------VV"),
        Case("s6d", seeInDark: 0, eyeLuminosity: 0,
            "..........L | ----------V",
            "..........L | ----------V",
            "..........L | ----------V",
            ".........WL | -----------",
            ".........WL | -----------",
            ".....@...WL | -----------",
            ".........WL | -----------",
            ".........WL | -----------",
            "..........L | ----------V",
            "..........L | ----------V",
            "..........L | ----------V"),
        Case("s6e", seeInDark: 0, eyeLuminosity: 0,
            "..........L | ----------V",
            "..........L | ----------V",
            "..........L | ----------V",
            "..........M | ----------V",
            "..........M | ----------V",
            ".....@....M | ----------V",
            "..........M | ----------V",
            "..........M | ----------V",
            "..........L | ----------V",
            "..........L | ----------V",
            "..........L | ----------V"),
        Case("s6f", seeInDark: 0, eyeLuminosity: 0,
            "..........L | ----------V",
            "..........L | ----------V",
            "..........L | ----------V",
            "..........L | ------VVVVV",
            "..........L | ------VVVVV",
            ".....@..3.L | ------VVVVV",
            "..........L | ------VVVVV",
            "..........L | ------VVVVV",
            "..........L | ----------V",
            "..........L | ----------V",
            "..........L | ----------V"),
        Case("s7b", seeInDark: 0, eyeLuminosity: 0,
            "........... | -----------",
            "........... | -----------",
            "........... | -----------",
            "........... | -----VVVVV-",
            "........... | -----VVVVV-",
            ".....@.c... | -----VVV---",
            "........... | -----VVVVV-",
            "........... | -----VVVVV-",
            "........... | -----------",
            "........... | -----------",
            "........... | -----------"),
        Case("t1", seeInDark: 0, eyeLuminosity: 0,
            "........... | -----------",
            "........... | -----------",
            "........... | -----------",
            "........... | -------VVVV",
            ".......W... | -----------",
            ".....@.W3.. | -----------",
            ".......W... | -----------",
            "........... | -------VVVV",
            "........... | -----------",
            "........... | -----------",
            "........... | -----------"),
        Case("t1b", seeInDark: 0, eyeLuminosity: 0,
            "........... | -----------",
            "........... | -----VVVVVV",
            "........... | -----VVVVVV",
            "........... | -----VVVVVV",
            ".......W... | -----VVV---",
            ".....@.W5.. | -----VVV---",
            ".......W... | -----VVV---",
            "........... | -----VVVVVV",
            "........... | -----VVVVVV",
            "........... | -----VVVVVV",
            "........... | -----------"),
        Case("t3", seeInDark: 0, eyeLuminosity: 0,
            "......W.... | -----------",
            "......W.... | ----------V",
            "......W.... | ---------VV",
            "......W.... | ----VVV-VVV",
            "......W4... | ----VVVVVVV",
            ".....@..... | ----VVVVVVV",
            "......W.... | ----VVVVVVV",
            "......W.... | ----VVV-VVV",
            "......W.... | -----------",
            "......W.... | -----------",
            "......W.... | -----------"),
        Case("t4", seeInDark: 0, eyeLuminosity: 0,
            "......W.... | -----------",
            "......W.... | ----------V",
            "......W.... | ---------VV",
            "......W.... | ----VVV-VVV",
            "......W.... | ----VVVVVVV",
            ".....@..5.. | ----VVVVVVV",
            "......W.... | ----VVVVVVV",
            "......W.... | ----VVV-VVV",
            "......W.... | ---------VV",
            "......W.... | ----------V",
            "......W.... | -----------"),
        Case("t5", seeInDark: 0, eyeLuminosity: 0,
            "........... | -----------",
            "........... | -----------",
            ".....4..... | -----------",
            "WWWWWWWWWWW | -----------",
            ".....W..... | -----------",
            ".....@..... | -----------",
            "........... | -----------",
            "........... | -----------",
            "........... | -----------",
            "........... | -----------",
            "........... | -----------"),
        Case("t7", seeInDark: 0, eyeLuminosity: 0,
            "........... | -----------",
            "........... | -----------",
            ".....5..... | -V-------V-",
            "...WWWWW... | -VVV---VVV-",
            "........... | -VVV---VVV-",
            ".....@..... | -----------",
            "........... | -----------",
            "........... | -----------",
            "........... | -----------",
            "........... | -----------",
            "........... | -----------"),
        Case("t8", seeInDark: 0, eyeLuminosity: 0,
            "........... | -VVV---VVV-",
            ".....5..... | -VVV---VVV-",
            "........... | -VVV---VVV-",
            "....WWW.... | -VVVVVVVVV-",
            "........... | -VVVVVVVVV-",
            ".....@..... | -VVVVVVVVV-",
            "........... | -----------",
            "........... | -----------",
            "........... | -----------",
            "........... | -----------",
            "........... | -----------"),
        Case("w1", seeInDark: 0, eyeLuminosity: 0,
            "........... | -----------",
            "........... | -----------",
            "........... | -----------",
            "........... | -----------",
            ".......1... | -------V---",
            ".....@.W... | -------V---",
            ".......1... | -------V---",
            "........... | -----------",
            "........... | -----------",
            "........... | -----------",
            "........... | -----------"),
        Case("w2", seeInDark: 0, eyeLuminosity: 0,
            "........... | -----------",
            "........... | -----------",
            "........... | -----------",
            "........... | -----------",
            ".......1... | -------V---",
            ".....@1WW1. | ------VV---",
            ".......1... | -------V---",
            "........... | -----------",
            "........... | -----------",
            "........... | -----------",
            "........... | -----------"),
        Case("w3", seeInDark: 0, eyeLuminosity: 0,
            "........... | -----------",
            "........... | -----------",
            "........... | -----------",
            "........... | -----------",
            ".......W1.. | -----------",
            ".....@.1W.. | -------V---",
            "........... | -----------",
            "........... | -----------",
            "........... | -----------",
            "........... | -----------",
            "........... | -----------"),
        Case("w4", seeInDark: 0, eyeLuminosity: 0,
            "........... | -----------",
            "........... | -----------",
            "........... | -----------",
            ".......1W.. | -------V---",
            "........W.. | -----------",
            ".....@.1W.. | -------V---",
            "........W.. | -----------",
            ".......1W.. | -------V---",
            "........... | -----------",
            "........... | -----------",
            "........... | -----------"),
        // Spots in vgstation13's maintenance tunnels (Box) on dd.exe, with vg's lighting overlays, moody lights and walls
        Case("vg_maintenance_2", seeInDark: 2, eyeLuminosity: 0,
            "111a1a112a112a1 | ---VV----------",
            "111a1a111a111a1 | ---VV----------",
            "111a1a211a211a2 | ---VV----------",
            "111a1aaaaaaaaab | ---VVVVVVVVVV--",
            "111a111..2...W1 | ---VVVV-VVV----",
            "111W.........W1 | --------VVV----",
            "111W......WWWW1 | ------VVVVV----",
            "111W...@..b..b1 | ------VVVVV----",
            "111WWWWWWWWWWW1 | ------VVVVV----",
            "111111111111111 | ---------------",
            "111111111111111 | ---------------",
            "111111111111111 | ---------------",
            "111111111111111 | ---------------",
            "111111111111111 | ---------------",
            "111111111111111 | ---------------"),
        Case("vg_auxcharge_2", seeInDark: 2, eyeLuminosity: 2,
            "111111111111111 | ---VVVV--------",
            "111111111111111 | ----VVV--------",
            "111111111111111 | -----VV--------",
            "1111WW.WW111111 | ----VV---------",
            "1111W...W111111 | ----VVVVV------",
            "1111W2.2W111111 | ----VVVVV------",
            "1111W2.2W111111 | ----VVVVV------",
            "1111W..@WW....W | ----VVVVV------",
            ".WWaaabaa1..... | ----VVVVV------",
            "...1111111..... | ---------------",
            "...1111111....W | ---------------",
            "WWWaaabaaaWWW.W | ---------------",
            "W11111111111W.a | ---------------",
            "W11111111111W.a | ---------------",
            "W11111111111Wba | ---------------"),
        Case("vg_auxcharge_0", seeInDark: 0, eyeLuminosity: 2,
            "111111111111111 | ---VVVV--------",
            "111111111111111 | ----VVV--------",
            "111111111111111 | -----VV--------",
            "1111WW.WW111111 | ----VV---------",
            "1111W...W111111 | ----VVVVV------",
            "1111W2.2W111111 | ----VVVVV------",
            "1111W2.2W111111 | ----VVVVV------",
            "1111W..@WW....W | ----VVVVV------",
            ".WWaaabaa1..... | ----VVVVV------",
            "...1111111..... | ---------------",
            "...1111111....W | ---------------",
            "WWWaaabaaaWWW.W | ---------------",
            "W11111111111W.a | ---------------",
            "W11111111111W.a | ---------------",
            "W11111111111Wba | ---------------"),
        Case("vg_fportsolar_2", seeInDark: 2, eyeLuminosity: 0,
            "111111111111111 | VVVVVVVVVVVVVVV",
            "111111111111111 | VVVVVVVVVVVVVVV",
            "111111111111111 | VVVVVVVVVVVVVVV",
            "111111111111111 | VVVVVVVVVVVVVVV",
            "111111111111111 | VVVVVVVVVVVVVVV",
            "111111111111111 | VVVVVVVVVVVVVVV",
            "111111111111111 | VVVVVVVVVVVVVVV",
            "111111b@1111111 | ------VVVVVVVVV",
            "111111111111111 | VVVVVVVVVVVVVVV",
            "111111b11111111 | VVVVVVVVVVVVVVV",
            "1111a111a111111 | VVVVVVVVVVVVVVV",
            "1111a111a111111 | VVV-VVVVVVVVVVV",
            "1111a212a111111 | VV--VVVVVVVVVVV",
            "1111aabaa11WWWW | V---VVVVVVV----",
            "11111a21abWW... | --------VVV----"),
        Case("vg_fportsolar_8", seeInDark: 8, eyeLuminosity: 0,
            "111111111111111 | VVVVVVVVVVVVVVV",
            "111111111111111 | VVVVVVVVVVVVVVV",
            "111111111111111 | VVVVVVVVVVVVVVV",
            "111111111111111 | VVVVVVVVVVVVVVV",
            "111111111111111 | VVVVVVVVVVVVVVV",
            "111111111111111 | VVVVVVVVVVVVVVV",
            "111111111111111 | VVVVVVVVVVVVVVV",
            "111111b@1111111 | ------VVVVVVVVV",
            "111111111111111 | VVVVVVVVVVVVVVV",
            "111111b11111111 | VVVVVVVVVVVVVVV",
            "1111a111a111111 | VVVVVVVVVVVVVVV",
            "1111a111a111111 | VVV-VVVVVVVVVVV",
            "1111a212a111111 | VV--VVVVVVVVVVV",
            "1111aabaa11WWWW | V---VVVVVVVVVVV",
            "11111a21abWW... | --------VVVV---"),
        Case("vg_disposal_2", seeInDark: 2, eyeLuminosity: 2,
            "1111a..WWWWWWWW | ---------------",
            "a212a.......... | ---------------",
            "1112aWbWWabaaaa | ----VVVV-VVVVVV",
            "1111a..W1112111 | ----VVVVVVVVVVV",
            "b112a2.11111111 | ----VVVVVVVVVVV",
            "1111a..11121121 | ----VVVVVVVVVVV",
            "1111a..11111212 | ----V-VVVVVVVVV",
            "1111a..@1a21aaa | ----V-VVVV-----",
            "1112a..b.11bW11 | ----VVVVVVVVV--",
            "1111a22W...1aaa | ----VVVVV-VVV--",
            "1111a11111.b122 | ----VVV-VVVV---",
            "1111a1111111111 | ----VVV-VVVVVVV",
            "111111111111111 | ----VVV-VVVVVVV",
            "111111111111211 | ---VVVV-VVVVVVV",
            "111111111111... | --VVVVV-VVVVVV-"),
        Case("vg_disposal_8", seeInDark: 8, eyeLuminosity: 2,
            "1111a..WWWWWWWW | ---------------",
            "a212a.......... | ---------------",
            "1112aWbWWabaaaa | ----VVVVVVVVVVV",
            "1111a..W1112111 | ----VVVVVVVVVVV",
            "b112a2.11111111 | ----VVVVVVVVVVV",
            "1111a..11121121 | ----VVVVVVVVVVV",
            "1111a..11111212 | ----VVVVVVVVVVV",
            "1111a..@1a21aaa | ----VVVVVV-----",
            "1112a..b.11bW11 | ----VVVVVVVVV--",
            "1111a22W...1aaa | ----VVVVVVVVV--",
            "1111a11111.b122 | ----VVV-VVVV---",
            "1111a1111111111 | ----VVV-VVVVVVV",
            "111111111111111 | ----VVV-VVVVVVV",
            "111111111111211 | ---VVVV-VVVVVVV",
            "111111111111... | --VVVVV-VVVVVVV")
    ];

    private static TestCaseData Case(string name, int seeInDark, int eyeLuminosity, params string[] rows) {
        return new TestCaseData(seeInDark, eyeLuminosity, rows).SetName(name);
    }

    [TestCaseSource(nameof(ByondCases))]
    public void MatchesByond(int seeInDark, int eyeLuminosity, string[] rows) {
        var tiles = ParseMap(rows, eyeLuminosity);

        ViewAlgorithm.CalculateVisibility(tiles, seeInDark: seeInDark);

        var expected = Array.ConvertAll(rows, row => row.Split(" | ")[1]);
        Assert.That(Render(tiles, tile => tile.IsVisible), Is.EqualTo(expected));
    }

    private static readonly string[] PillarMap = [
        "..... | -----",
        "..W.. | -----",
        "..@.. | -----",
        "..... | -----",
        "..... | -----"
    ];

    [Test]
    public void UnlitTilesKeepLineOfSight() {
        // Nothing is lit, but viewers() still needs to know what the eye has a line of sight to (for SEE_MOBS etc)
        var dark = ParseMap(PillarMap, 0);
        var ignoringLight = ParseMap(PillarMap, 0);

        ViewAlgorithm.CalculateVisibility(dark);
        ViewAlgorithm.CalculateVisibility(ignoringLight, ignoreLight: true);

        Assert.That(Render(dark, tile => tile.IsVisible), Has.All.EqualTo("-----"));
        Assert.That(Render(dark, tile => (tile.Visibility & ViewAlgorithm.VisibilityFlags.LineOfSight) != 0),
            Is.EqualTo(Render(ignoringLight, tile => tile.IsVisible)));
    }

    [Test]
    public void IgnoreLightSeesInTheDark() {
        // hearers() only cares about line of sight
        var tiles = ParseMap(PillarMap, 0);

        ViewAlgorithm.CalculateVisibility(tiles, ignoreLight: true);

        var visible = Render(tiles, tile => tile.IsVisible);
        Assert.That(visible[0][2], Is.EqualTo('-'), "The tile behind the wall is out of sight");
        Assert.That(visible[1..], Has.All.EqualTo("VVVVV"));
    }

    [Test]
    public void HugeLightsAndSeeInDarkCoverTheGrid() {
        // vg gives ghosts see_in_dark 100
        var tiles = ParseMap([
            "....... | -------",
            "....... | -------",
            "....... | -------",
            "...@... | -------",
            "....... | -------",
            "....... | -------",
            "....... | -------"
        ], 0);

        ViewAlgorithm.CalculateVisibility(tiles, seeInDark: 100);
        Assert.That(Render(tiles, tile => tile.IsVisible), Has.All.EqualTo("VVVVVVV"));

        tiles = ParseMap([
            "....... | -------",
            "....... | -------",
            "....... | -------",
            "...@... | -------",
            "....... | -------",
            "....... | -------",
            "....... | -------"
        ], int.MaxValue);

        ViewAlgorithm.CalculateVisibility(tiles);
        Assert.That(Render(tiles, tile => tile.IsVisible), Has.All.EqualTo("VVVVVVV"));
    }

    private static ViewAlgorithm.Tile?[,] ParseMap(string[] rows, int eyeLuminosity) {
        var map = Array.ConvertAll(rows, row => row.Split(" | ")[0]);
        var width = map[0].Length;
        var height = map.Length;
        var tiles = new ViewAlgorithm.Tile?[width, height];

        for (int row = 0; row < height; row++) {
            for (int x = 0; x < width; x++) {
                var c = map[row][x];
                var y = height - 1 - row;
                var tile = new ViewAlgorithm.Tile {
                    DeltaX = x - width / 2,
                    DeltaY = y - height / 2
                };

                switch (c) {
                    case '.':
                        break;
                    case '@':
                        tile.Luminosity = eyeLuminosity;
                        break;
                    case 'W':
                        tile.Opaque = true;
                        break;
                    case 'L':
                        tile.Lit = true;
                        break;
                    case 'M':
                        tile.Opaque = true;
                        tile.Lit = true;
                        break;
                    case >= '1' and <= '9':
                        tile.Luminosity = c - '0';
                        break;
                    case >= 'a' and <= 'i':
                        tile.Opaque = true;
                        tile.Luminosity = c - 'a' + 1;
                        break;
                    default:
                        throw new ArgumentException($"Unknown map character '{c}'");
                }

                tiles[x, y] = tile;
            }
        }

        return tiles;
    }

    private static string[] Render(ViewAlgorithm.Tile?[,] tiles, Func<ViewAlgorithm.Tile, bool> visible) {
        var width = tiles.GetLength(0);
        var height = tiles.GetLength(1);
        var rows = new string[height];

        for (int row = 0; row < height; row++) {
            var chars = new char[width];

            for (int x = 0; x < width; x++)
                chars[x] = tiles[x, height - 1 - row] is { } tile && visible(tile) ? 'V' : '-';
            rows[row] = new string(chars);
        }

        return rows;
    }
}
