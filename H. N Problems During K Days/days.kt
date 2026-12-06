import java.io.*
import java.util.*

fun main() {
    val st = StringTokenizer(BufferedReader(InputStreamReader(System.`in`)).readLine())
    val n = st.nextToken().toLong()
    val k = st.nextToken().toInt()

    if (n < k.toLong() * (k + 1) / 2) {
        println("NO")
        return
    }

    val a = LongArray(k)
    var rem = n
    var prev = 0L

    for (i in 0 until k) {
        val m = (k - i - 1).toLong()                 
        // largest x such that x + (x+1) + ... + (x+m) <= rem
        var x = (rem - m * (m + 1) / 2) / (m + 1)
        if (i > 0) x = minOf(x, 2 * prev)            
        a[i] = x
        rem -= x
        prev = x
    }

    if (rem != 0L) {
        println("NO")
    } else {
        val sb = StringBuilder()
        sb.append("YES\n")
        for (i in 0 until k) {
            if (i > 0) sb.append(' ')
            sb.append(a[i])
        }
        println(sb)
    }
}