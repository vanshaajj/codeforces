import java.io.*
import java.util.*

fun main() {
    val br = BufferedReader(InputStreamReader(System.`in`))
    val t = br.readLine().trim().toInt()
    val sb = StringBuilder()

    repeat(t) {
        val st = StringTokenizer(br.readLine())
        val h = st.nextToken().toInt()
        val m = st.nextToken().toInt()
        sb.append(1440 - (h * 60 + m)).append('\n')
    }
    print(sb)
}