import java.io.*

fun main() {
    val br = BufferedReader(InputStreamReader(System.`in`))
    val n = br.readLine().trim().toInt()
    val sb = StringBuilder()

    repeat(n) {
        val s = br.readLine().trim()
        val seen = BooleanArray(26)
        var distinct = true
        var lo = 26
        var hi = -1

        for (ch in s) {
            val c = ch - 'a'
            if (seen[c]) distinct = false
            seen[c] = true
            if (c < lo) lo = c
            if (c > hi) hi = c
        }

       
        val ok = distinct && hi - lo + 1 == s.length
        sb.append(if (ok) "Yes" else "No").append('\n')
    }
    print(sb)
}