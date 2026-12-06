import com.healthmarketscience.jackcess.*;
import com.healthmarketscience.jackcess.impl.*;
import java.io.File;
import java.lang.reflect.Method;
import java.util.*;

/**
 * Opens an Access file with Jackcess and checks every table: the rows read, and per index that it holds exactly the rows it should (rows without a
 * value are left out of an index that ignores nulls), in the order of Jackcess's own keys, and that a search finds every row's key.
 * Prints a line per index, the relationships, the saved queries as Jackcess reads them (its own SQL of MSysQueries), then "OK" or "PROBLEMS n".
 */
public class Check {
    private static Method createEntryBytes;

    public static void main(String[] args) throws Exception {
        createEntryBytes = IndexData.class.getDeclaredMethod("createEntryBytes", Object[].class);
        createEntryBytes.setAccessible(true);
        try (Database db = new DatabaseBuilder(new File(args[0])).setReadOnly(true).open()) {
            System.out.println("format " + db.getFileFormat());
            List<Table> tables = new ArrayList<>();
            for (String name : db.getTableNames()) tables.add(db.getTable(name));
            for (String name : new String[] { "MSysObjects", "MSysACEs", "MSysRelationships", "MSysQueries" }) {
                Table t = db.getSystemTable(name);
                if (t != null) tables.add(t);
            }
            int problems = 0;
            for (Table table : tables) {
                List<Row> rows = new ArrayList<>();
                for (Row row : table) rows.add(row);
                if (rows.size() != table.getRowCount()) {
                    System.out.println("ROWCOUNT " + table.getName() + " tdef " + table.getRowCount() + " read " + rows.size());
                    problems++;
                }
                for (Index index : table.getIndexes()) {
                    problems += checkIndex(table, (IndexImpl) index, rows);
                }
            }
            for (Relationship r : db.getRelationships()) {
                System.out.println("rel " + r.getName() + " " + r.getFromTable().getName() + "->" + r.getToTable().getName() + " integrity " + r.hasReferentialIntegrity());
            }
            for (com.healthmarketscience.jackcess.query.Query q : db.getQueries()) {
                String sql;
                try { sql = q.toSQLString().replace("\r\n", "⏎").trim(); } catch (Exception e) { sql = "UNREADABLE " + e.getMessage(); }
                System.out.println("query " + q.getName() + " " + q.getType() + " " + sql);
            }
            System.out.println(problems == 0 ? "OK" : "PROBLEMS " + problems);
        }
    }

    private static Object[] values(Table table, Row row) {
        Object[] values = new Object[table.getColumnCount()];
        for (Column c : table.getColumns()) values[c.getColumnIndex()] = row.get(c.getName());
        return values;
    }

    private static int compare(byte[] a, byte[] b) {
        int length = Math.min(a.length, b.length);
        for (int i = 0; i < length; i++) {
            int x = a[i] & 0xFF, y = b[i] & 0xFF;
            if (x != y) return x < y ? -1 : 1;
        }
        return Integer.compare(a.length, b.length);
    }

    private static int checkIndex(Table table, IndexImpl index, List<Row> rows) throws Exception {
        String label = table.getName() + "." + index.getName() + (index.isForeignKey() ? " FK" : "");
        IndexData data = index.getIndexData();
        List<String> columns = new ArrayList<>();
        for (Index.Column c : index.getColumns()) columns.add(c.getName());

        // the rows the index should hold
        Set<RowId> expected = new HashSet<>();
        for (Row r : rows) {
            boolean allNull = true;
            for (String c : columns) if (r.get(c) != null) allNull = false;
            if (!(index.shouldIgnoreNulls() && allNull)) expected.add(r.getId());
        }

        // what it holds, in its order
        List<Row> ordered = new ArrayList<>();
        try {
            for (Row r : CursorBuilder.createCursor(index)) ordered.add(r);
        } catch (Exception e) {
            System.out.println("ITERATE " + label + ": " + e);
            return 1;
        }
        int problems = 0;
        Set<RowId> held = new HashSet<>();
        for (Row r : ordered) held.add(r.getId());
        if (!held.equals(expected) || ordered.size() != expected.size()) {
            System.out.println("ENTRIES " + label + " index " + ordered.size() + " rows " + expected.size());
            problems++;
        }

        // Jackcess's keys of a descending Dezimal column in a Jet 4 file are not Jet's (Jet flips the whole ascending key; ThixData's
        // IndexKeyTests hold the keys to Jet's own): only the entries are checked there
        boolean legacy = ((DatabaseImpl) table.getDatabase()).getFormat().LEGACY_NUMERIC_INDEXES;
        for (Index.Column c : index.getColumns()) {
            if (legacy && !c.isAscending() && c.getColumn().getType() == DataType.NUMERIC) {
                System.out.println("  " + label + " entries " + ordered.size() + " (Jet 4 descending Dezimal: order not checked)");
                return problems;
            }
        }

        int disorder = 0;
        byte[] previous = null;
        RowId previousId = null;
        for (Row r : ordered) {
            byte[] key = (byte[]) createEntryBytes.invoke(data, (Object) values(table, r));
            if (previous != null) {
                int order = compare(previous, key);
                if (order > 0 || (order == 0 && previousId.compareTo(r.getId()) >= 0)) {
                    if (disorder++ < 3) System.out.println("ORDER " + label + " at " + r.getId());
                }
            }
            previous = key;
            previousId = r.getId();
        }
        if (disorder > 0) problems++;

        // a search for every row's key lands on the group of entries with that key, and the row is in it (different texts share a key:
        // "Köln"/"köln", "Straße"/"STRASSE")
        int missing = 0;
        for (Row r : rows) {
            if (!expected.contains(r.getId())) continue;
            Object[] key = new Object[columns.size()];
            for (int i = 0; i < key.length; i++) key[i] = r.get(columns.get(i));
            byte[] rowKey = (byte[]) createEntryBytes.invoke(data, (Object) values(table, r));
            IndexCursor cursor = CursorBuilder.createCursor(index);
            cursor.findClosestRowByEntry(key);
            boolean found = false;
            Row current = cursor.getCurrentRow();
            while (current != null) {
                byte[] currentKey = (byte[]) createEntryBytes.invoke(data, (Object) values(table, current));
                if (compare(currentKey, rowKey) != 0) break;
                if (current.getId().equals(r.getId())) { found = true; break; }
                current = cursor.moveToNextRow() ? cursor.getCurrentRow() : null;
            }
            if (!found) {
                if (missing++ < 3) System.out.println("NOTFOUND " + label + " " + Arrays.toString(key));
            }
        }
        if (missing > 0) problems++;
        System.out.println("  " + label + " entries " + ordered.size() + " disorder " + disorder + " missing " + missing);
        return problems;
    }
}
