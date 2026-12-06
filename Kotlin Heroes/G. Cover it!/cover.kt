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

fun main() {
    val maxN = 200005
    val head = IntArray(maxN)
    val nxt = IntArray(2 * maxN)
    val to = IntArray(2 * maxN)
    val depth = IntArray(maxN)
    val queue = IntArray(maxN)

    val t = readInt()
    val sb = StringBuilder()

    repeat(t) {
        val n = readInt()
        val m = readInt()

        for (i in 1..n) {
            head[i] = -1
            depth[i] = -1
        }
        var cnt = 0
        repeat(m) {
            val u = readInt()
            val v = readInt()
            to[cnt] = v; nxt[cnt] = head[u]; head[u] = cnt++
            to[cnt] = u; nxt[cnt] = head[v]; head[v] = cnt++
        }

       
        var qh = 0
        var qt = 0
        queue[qt++] = 1
        depth[1] = 0
        var even = 0
        var odd = 0
        while (qh < qt) {
            val u = queue[qh++]
            if (depth[u] and 1 == 0) even++ else odd++
            var e = head[u]
            while (e != -1) {
                val v = to[e]
                if (depth[v] == -1) {
                    depth[v] = depth[u] + 1
                    queue[qt++] = v
                }
                e = nxt[e]
            }
        }

        val parity = if (even <= odd) 0 else 1
        sb.append(if (parity == 0) even else odd).append('\n')
        var first = true
        for (i in 1..n) {
            if (depth[i] and 1 == parity) {
                if (!first) sb.append(' ')
                sb.append(i)
                first = false
            }
        }
        sb.append('\n')
    }
    print(sb)
}