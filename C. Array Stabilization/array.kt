import java.io.*
import java.util.*

fun main() {
    val br = BufferedReader(InputStreamReader(System.`in`))
    val n = br.readLine().trim().toInt()
    val st = StringTokenizer(br.readLine())

    var min1 = Int.MAX_VALUE   
    var min2 = Int.MAX_VALUE  
    var max1 = Int.MIN_VALUE  
    var max2 = Int.MIN_VALUE   

    repeat(n) {
        val x = st.nextToken().toInt()
        if (x < min1) { min2 = min1; min1 = x } else if (x < min2) { min2 = x }
        if (x > max1) { max2 = max1; max1 = x } else if (x > max2) { max2 = x }
    }

    // remove the maximum or remove the minimum
    println(minOf(max2 - min1, max1 - min2))
}