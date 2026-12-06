import java.io.*

fun main() {
    val s = BufferedReader(InputStreamReader(System.`in`)).readLine().trim()


    val open = s.indexOf('[')
    if (open == -1) {
        println(-1)
        return
    }
    val c1 = s.indexOf(':', open + 1)
    if (c1 == -1) {
        println(-1)
        return
    }

    // last ']' and the last ':' before it
    val close = s.lastIndexOf(']')
    if (close == -1) {
        println(-1)
        return
    }
    val c2 = if (close == 0) -1 else s.lastIndexOf(':', close - 1)
    if (c2 == -1 || c2 <= c1) {
        println(-1)
        return
    }

    
    var bars = 0
    for (i in c1 + 1 until c2) {
        if (s[i] == '|') bars++
    }
    println(4 + bars)
}