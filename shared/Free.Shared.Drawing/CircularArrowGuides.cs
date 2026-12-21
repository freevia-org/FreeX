namespace Free.Shared.Drawing;

internal static class CircularArrowGuides
{
    // ECMA-376 DrawingML presetShapeDefinitions.xml, circularArrow/gdLst.
    // https://github.com/plutext/docx4j/blob/master/docx4j-core/src/main/resources/org/docx4j/model/shapes/presetShapeDefinitions.xml
    internal const string Formulas = """
    a5 pin 0 adj5 25000
    maxAdj1 */ a5 2 1
    a1 pin 0 adj1 maxAdj1
    enAng pin 1 adj3 21599999
    stAng pin 0 adj4 21599999
    th */ ss a1 100000
    thh */ ss a5 100000
    th2 */ th 1 2
    rw1 +- wd2 th2 thh
    rh1 +- hd2 th2 thh
    rw2 +- rw1 0 th
    rh2 +- rh1 0 th
    rw3 +- rw2 th2 0
    rh3 +- rh2 th2 0
    wtH sin rw3 enAng
    htH cos rh3 enAng
    dxH cat2 rw3 htH wtH
    dyH sat2 rh3 htH wtH
    xH +- hc dxH 0
    yH +- vc dyH 0
    rI min rw2 rh2
    u1 */ dxH dxH 1
    u2 */ dyH dyH 1
    u3 */ rI rI 1
    u4 +- u1 0 u3
    u5 +- u2 0 u3
    u6 */ u4 u5 u1
    u7 */ u6 1 u2
    u8 +- 1 0 u7
    u9 sqrt u8
    u10 */ u4 1 dxH
    u11 */ u10 1 dyH
    u12 +/ 1 u9 u11
    u13 at2 1 u12
    u14 +- u13 21600000 0
    u15 ?: u13 u13 u14
    u16 +- u15 0 enAng
    u17 +- u16 21600000 0
    u18 ?: u16 u16 u17
    u19 +- u18 0 cd2
    u20 +- u18 0 21600000
    u21 ?: u19 u20 u18
    maxAng abs u21
    aAng pin 0 adj2 maxAng
    ptAng +- enAng aAng 0
    wtA sin rw3 ptAng
    htA cos rh3 ptAng
    dxA cat2 rw3 htA wtA
    dyA sat2 rh3 htA wtA
    xA +- hc dxA 0
    yA +- vc dyA 0
    wtE sin rw1 stAng
    htE cos rh1 stAng
    dxE cat2 rw1 htE wtE
    dyE sat2 rh1 htE wtE
    xE +- hc dxE 0
    yE +- vc dyE 0
    dxG cos thh ptAng
    dyG sin thh ptAng
    xG +- xH dxG 0
    yG +- yH dyG 0
    dxB cos thh ptAng
    dyB sin thh ptAng
    xB +- xH 0 dxB 0
    yB +- yH 0 dyB 0
    sx1 +- xB 0 hc
    sy1 +- yB 0 vc
    sx2 +- xG 0 hc
    sy2 +- yG 0 vc
    rO min rw1 rh1
    x1O */ sx1 rO rw1
    y1O */ sy1 rO rh1
    x2O */ sx2 rO rw1
    y2O */ sy2 rO rh1
    dxO +- x2O 0 x1O
    dyO +- y2O 0 y1O
    dO mod dxO dyO 0
    q1 */ x1O y2O 1
    q2 */ x2O y1O 1
    DO +- q1 0 q2
    q3 */ rO rO 1
    q4 */ dO dO 1
    q5 */ q3 q4 1
    q6 */ DO DO 1
    q7 +- q5 0 q6
    q8 max q7 0
    sdelO sqrt q8
    ndyO */ dyO -1 1
    sdyO ?: ndyO -1 1
    q9 */ sdyO dxO 1
    q10 */ q9 sdelO 1
    q11 */ DO dyO 1
    dxF1 +/ q11 q10 q4
    q12 +- q11 0 q10
    dxF2 */ q12 1 q4
    adyO abs dyO
    q13 */ adyO sdelO 1
    q14 */ DO dxO -1
    dyF1 +/ q14 q13 q4
    q15 +- q14 0 q13
    dyF2 */ q15 1 q4
    q16 +- x2O 0 dxF1
    q17 +- x2O 0 dxF2
    q18 +- y2O 0 dyF1
    q19 +- y2O 0 dyF2
    q20 mod q16 q18 0
    q21 mod q17 q19 0
    q22 +- q21 0 q20
    dxF ?: q22 dxF1 dxF2
    dyF ?: q22 dyF1 dyF2
    sdxF */ dxF rw1 rO
    sdyF */ dyF rh1 rO
    xF +- hc sdxF 0
    yF +- vc sdyF 0
    x1I */ sx1 rI rw2
    y1I */ sy1 rI rh2
    x2I */ sx2 rI rw2
    y2I */ sy2 rI rh2
    dxI +- x2I 0 x1I
    dyI +- y2I 0 y1I
    dI mod dxI dyI 0
    v1 */ x1I y2I 1
    v2 */ x2I y1I 1
    DI +- v1 0 v2
    v3 */ rI rI 1
    v4 */ dI dI 1
    v5 */ v3 v4 1
    v6 */ DI DI 1
    v7 +- v5 0 v6
    v8 max v7 0
    sdelI sqrt v8
    v9 */ sdyO dxI 1
    v10 */ v9 sdelI 1
    v11 */ DI dyI 1
    dxC1 +/ v11 v10 v4
    v12 +- v11 0 v10
    dxC2 */ v12 1 v4
    adyI abs dyI
    v13 */ adyI sdelI 1
    v14 */ DI dxI -1
    dyC1 +/ v14 v13 v4
    v15 +- v14 0 v13
    dyC2 */ v15 1 v4
    v16 +- x1I 0 dxC1
    v17 +- x1I 0 dxC2
    v18 +- y1I 0 dyC1
    v19 +- y1I 0 dyC2
    v20 mod v16 v18 0
    v21 mod v17 v19 0
    v22 +- v21 0 v20
    dxC ?: v22 dxC1 dxC2
    dyC ?: v22 dyC1 dyC2
    sdxC */ dxC rw2 rI
    sdyC */ dyC rh2 rI
    xC +- hc sdxC 0
    yC +- vc sdyC 0
    ist0 at2 sdxC sdyC
    ist1 +- ist0 21600000 0
    istAng ?: ist0 ist0 ist1
    isw1 +- stAng 0 istAng
    isw2 +- isw1 0 21600000
    iswAng ?: isw1 isw2 isw1
    p1 +- xF 0 xC
    p2 +- yF 0 yC
    p3 mod p1 p2 0
    p4 */ p3 1 2
    p5 +- p4 0 thh
    xGp ?: p5 xF xG
    yGp ?: p5 yF yG
    xBp ?: p5 xC xB
    yBp ?: p5 yC yB
    en0 at2 sdxF sdyF
    en1 +- en0 21600000 0
    en2 ?: en0 en0 en1
    sw0 +- en2 0 stAng
    sw1 +- sw0 21600000 0
    swAng ?: sw0 sw0 sw1
    wtI sin rw3 stAng
    htI cos rh3 stAng
    dxI cat2 rw3 htI wtI
    dyI sat2 rh3 htI wtI
    xI +- hc dxI 0
    yI +- vc dyI 0
    aI +- stAng 0 cd4
    aA +- ptAng cd4 0
    aB +- ptAng cd2 0
    idx cos rw1 2700000
    idy sin rh1 2700000
    il +- hc 0 idx
    ir +- hc idx 0
    it +- vc 0 idy
    ib +- vc idy 0
    """;
}
