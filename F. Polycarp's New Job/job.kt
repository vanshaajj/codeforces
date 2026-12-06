import java.io.*

private val BUF = ByteArray(1 shl 16)
private var bufLen = 0
private var bufPtr = 0

private fun readByte(): Int {
    if (bufPtr == bufLen) {
        bufLen = System.`in`.read(BUF, 0, BUF.size)
        bufPtr = 0
        if (bufLen <= 0) return -1
    }
    return BUF[bufPtr++].toInt()
}

private fun readInt(): Int {
    var c = readByte()
    while (c <= 32) c = readByte()
    var r = 0
    while (c > 32) {
        r = r * 10 + (c - 48)
        c = readByte()
    }
    return r
}

private fun readOp(): Int {
    var c = readByte()
    while (c <= 32) c = readByte()
    return c
}

fun main() {
    val n = readInt()
    var maxSmall = 0   
    var maxLarge = 0   
    val sb = StringBuilder()

    repeat(n) {
        val op = readOp()
        val a = readInt()
        val b = readInt()
        val lo = minOf(a, b)
        val hi = maxOf(a, b)
        if (op == '+'.code) {
            if (lo > maxSmall) maxSmall = lo
            if (hi > maxLarge) maxLarge = hi
        } else {
            sb.append(if (maxSmall <= lo && maxLarge <= hi) "YES\n" else "NO\n")
        }
    }
    print(sb)
}